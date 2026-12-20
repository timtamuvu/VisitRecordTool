using System;
using System.IO;
using System.Runtime.InteropServices;
using System.Collections.Generic;
// Subscribe to interface changes on the recording form. Do not read device paths from messages.
internal sealed class WindowsWavePort:IWavePort,IWaveIdentity,IWaveWatch,IWaveBacklog {
 [StructLayout(LayoutKind.Sequential,CharSet=CharSet.Unicode)]
 struct InterfaceFilter {public uint size,type,reserved;public Guid category;public ushort firstChar;}
 [DllImport("user32.dll",EntryPoint="RegisterDeviceNotificationW",ExactSpelling=true)]
 static extern IntPtr Register(IntPtr window,ref InterfaceFilter filter,uint flags);
 [DllImport("user32.dll",EntryPoint="UnregisterDeviceNotification",ExactSpelling=true)]
 static extern bool Unregister(IntPtr token);
 IntPtr notification,owner;
 volatile bool watching;
 bool watchFault;
 public bool Watching{get{return watching;}}
 public bool Attach(IntPtr window){
  if(window==IntPtr.Zero||!Available||!Released||watchFault)return false;
  if(notification!=IntPtr.Zero)return watching&&owner==window;
  var filter=new InterfaceFilter{size=(uint)Marshal.SizeOf(typeof(InterfaceFilter)),type=5};
  notification=Register(window,ref filter,4);
  if(notification==IntPtr.Zero)return false;
  owner=window;watching=true;return true;
 }
 public void Detach(){
  watching=false;
  if(notification==IntPtr.Zero)return;
  watchFault=true;
  if(!Unregister(notification))return;
  notification=IntPtr.Zero;owner=IntPtr.Zero;watchFault=false;
 }
 readonly WaveEndpoint endpoints=new WaveEndpoint(new WindowsWaveQuery());
 uint selectedIndex=uint.MaxValue;
 string activeKey;
 public string[] EndpointKeys(){
  if(!Watching||!Available||!Released)throw new InvalidOperationException("IDENTITY_UNAVAILABLE");
  return endpoints.Snapshot();
 }
 public bool IsBoundTo(string endpoint){
  IntPtr handle=h;
  uint index=selectedIndex;
  return Watching&&Available&&!Released&&endpoints.Matches(handle,index,endpoint)&&
   Watching&&Available&&!Released&&h==handle&&selectedIndex==index;
 }
 public bool Available{get{return WindowsWaveQuery.Supported&&!watchFault;}}

 public bool Released{get{return h==IntPtr.Zero;}}
 public bool Healthy{get{return activeKey!=null&&IsBoundTo(activeKey);}}
 [StructLayout(LayoutKind.Sequential,CharSet=CharSet.Unicode)]
 struct Caps {public ushort maker,product;public uint version;[MarshalAs(UnmanagedType.ByValTStr,SizeConst=32)]public string name;public uint formats;public ushort channels,reserved;}
 [DllImport("winmm.dll")] static extern uint waveInGetNumDevs();
 [DllImport("winmm.dll",CharSet=CharSet.Unicode)] static extern uint waveInGetDevCapsW(UIntPtr device,out Caps caps,uint size);
 public string[] Devices(){
  if(!Watching||!Available||!Released)throw new InvalidOperationException();
  var names=new List<string>();
  uint count=waveInGetNumDevs();
  for(uint i=0;i<count;i++){Caps caps;Check(waveInGetDevCapsW(new UIntPtr(i),out caps,(uint)Marshal.SizeOf(typeof(Caps))));names.Add(caps.name);}
  return names.ToArray();
 }
  [StructLayout(LayoutKind.Sequential,Pack=2)]
  struct Format {public ushort tag,channels;public uint rate,bytes;public ushort align,bits,extra;}
  [StructLayout(LayoutKind.Sequential)]
  struct Header {public IntPtr data;public uint size,actual;public UIntPtr user;public uint flags,loops;public IntPtr next;public UIntPtr reserved;}
  [DllImport("winmm.dll")] static extern uint waveInOpen(out IntPtr h,uint device,ref Format fmt,IntPtr callback,IntPtr context,uint flags);
  [DllImport("winmm.dll")] static extern uint waveInPrepareHeader(IntPtr h,IntPtr p,uint n);
  [DllImport("winmm.dll")] static extern uint waveInAddBuffer(IntPtr h,IntPtr p,uint n);
  [DllImport("winmm.dll")] static extern uint waveInStart(IntPtr h);
  [DllImport("winmm.dll")] static extern uint waveInStop(IntPtr h);
  [DllImport("winmm.dll")] static extern uint waveInReset(IntPtr h);
  [DllImport("winmm.dll")] static extern uint waveInUnprepareHeader(IntPtr h,IntPtr p,uint n);
  [DllImport("winmm.dll")] static extern uint waveInClose(IntPtr h);
  readonly List<IntPtr> ring=new List<IntPtr>(20);
  readonly uint size=(uint)Marshal.SizeOf<Header>();
  IntPtr h;
  public void Open(int selected){
   if(!Watching||!Available||!Released||selected<0)throw new InvalidOperationException();
   capacityUncertain=false;
   uint index=(uint)selected;selectedIndex=index;
   var f=new Format{tag=1,channels=1,rate=16000,bytes=32000,align=2,bits=16};
   Check(waveInOpen(out h,index,ref f,IntPtr.Zero,IntPtr.Zero,0));
   try{
    for(int i=0;i<20;i++){
     IntPtr p=Marshal.AllocHGlobal((int)size+3200);
     ClearPcm(p,(int)size);
     Marshal.StructureToPtr(new Header{data=IntPtr.Add(p,(int)size),size=3200},p,false);
     uint rc=waveInPrepareHeader(h,p,size);
     if(rc!=0){Marshal.FreeHGlobal(p);Check(rc);}
     ring.Add(p);Check(waveInAddBuffer(h,p,size));
    }

   }catch{try{Reset();}finally{Release();}throw;}
  }
  public void StartBound(string endpoint){StartChecked(endpoint,null,null);}
  internal void StartChecked(string endpoint,System.Threading.WaitHandle cancel,Func<bool> current){
   if(!Available||Released||!IsBoundTo(endpoint))throw new IOException("UNBOUND");
   if((current!=null&&!current())||(cancel!=null&&cancel.WaitOne(0)))throw new OperationCanceledException();
   Check(waveInStart(h));activeKey=endpoint;
  }
  static void Check(uint code){if(code!=0)throw new IOException();}
  public int Count{get{return ring.Count;}}
  bool capacityUncertain;
  public bool NoFreeInput{
   get{
    if(ring.Count!=20)throw new IOException("RING");
    return capacityUncertain||(Marshal.PtrToStructure<Header>(ring[ring.Count-1]).flags&1)!=0;
   }
  }
  public byte[] Take(int i){
   var p=ring[i];var b=Marshal.PtrToStructure<Header>(p);
   if((b.flags&1)==0||b.data!=IntPtr.Add(p,(int)size)||b.size!=3200||b.actual>3200||b.actual%2!=0)throw new IOException();
   byte[] copy=new byte[b.actual];Marshal.Copy(b.data,copy,0,copy.Length);return copy;
  }
  public byte[] Next(){
   var p=ring[0];if((Marshal.PtrToStructure<Header>(p).flags&1)==0)return null;
   var copy=Take(0);
   if(copy.Length!=3200)return copy;
   return GuardedRequeue(copy,()=>NoFreeInput,()=>waveInAddBuffer(h,p,size),
    ()=>{ring.RemoveAt(0);ring.Add(p);},()=>capacityUncertain=true);
  }
  internal static byte[] GuardedRequeue(byte[] copy,Func<bool> full,Func<uint> submit,Action rotate,Action uncertain){
   // Before submission the original header still belongs to the stop drain.
   if(full()){uncertain();Array.Clear(copy,0,copy.Length);return null;}
   return Requeue(copy,submit,()=>{
    // Check the old tail before rotation hides it. A concurrent completion
    // cannot prove continuity. The submitted header must still rotate once.
    try{if(full())uncertain();}catch{uncertain();}
    rotate();
   });
  }
  internal static byte[] Requeue(byte[] copy,Func<uint> submit,Action rotate){
   try{Check(submit());}
   catch(Exception fault){throw new WaveRequeueFailure(copy,fault);}
   rotate();return copy;
  }
  public void Stop(){Check(waveInStop(h));}
  public void Reset(){Check(waveInReset(h));}
  public void Release(){Unprepare();Close();}
  static readonly byte[] silence=new byte[3200];
  static void ClearPcm(IntPtr header,int headerBytes){
   Marshal.Copy(silence,0,IntPtr.Add(header,headerBytes),silence.Length);
  }
  // Only the allocation address is trusted, never a driver-returned data pointer.
  internal static void ReturnBuffer(IntPtr header,Func<uint> unprepare,Action release){
   Check(unprepare());
   ClearPcm(header,Marshal.SizeOf<Header>());
   release();
  }
  void Unprepare(){
   while(ring.Count>0){
    var p=ring[0];ReturnBuffer(p,()=>waveInUnprepareHeader(h,p,size),()=>{ring.RemoveAt(0);Marshal.FreeHGlobal(p);});
   }
  }
  public void Close(){Check(waveInClose(h));h=IntPtr.Zero;activeKey=null;selectedIndex=uint.MaxValue;}
}







