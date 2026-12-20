using System;
using System.IO;
using System.Text;
using System.Runtime.InteropServices;

internal interface IWaveQuery {
 uint Count();
 uint BoundIndex(IntPtr handle);
 uint Size(uint index);
 void Read(uint index,byte[] path);
}
internal sealed class WaveEndpoint {
 readonly IWaveQuery query;
 internal WaveEndpoint(IWaveQuery source){query=source;}
 string ReadKey(uint index){
  uint size=query.Size(index);
  if(size<4||size>65536||(size&1)!=0)throw new InvalidDataException("ENDPOINT_SIZE");
  byte[] value=new byte[size];
  try{
   for(int i=0;i<value.Length;i++)value[i]=0xff;
   query.Read(index,value);
   if(value[size-1]!=0||value[size-2]!=0||size!=query.Size(index))throw new InvalidDataException("ENDPOINT_CHANGED");
   string path=new UnicodeEncoding(false,false,true).GetString(value,0,value.Length-2);
   if(String.IsNullOrWhiteSpace(path)||path.IndexOf('\0')>=0||path.IndexOf('\uffff')>=0)throw new InvalidDataException("ENDPOINT_PATH");
   return path;
  }finally{Array.Clear(value,0,value.Length);}
 }
 internal string[] Snapshot(){
  uint count=query.Count();
  if(count>256)throw new InvalidDataException("ENDPOINT_COUNT");
  string[] names=new string[count];
  for(uint n=0;n<count;n++)names[n]=ReadKey(n);
  if(count!=query.Count())throw new InvalidDataException("ENDPOINT_CHANGED");
  return names;
 }
 internal bool Matches(IntPtr handle,uint selected,string expected){
  if(handle==IntPtr.Zero||String.IsNullOrWhiteSpace(expected))return false;
  try{
   uint count=query.Count();
   if(count>256||selected>=count||query.BoundIndex(handle)!=selected)return false;
   string actual=ReadKey(selected);
   return String.Equals(actual,expected,StringComparison.Ordinal)&&query.BoundIndex(handle)==selected&&
     query.Count()==count&&String.Equals(ReadKey(selected),actual,StringComparison.Ordinal)&&
     query.Count()==count&&query.BoundIndex(handle)==selected;
  }catch{return false;}
 }
}
internal sealed class WindowsWaveQuery:IWaveQuery {
 [DllImport("winmm.dll")]static extern uint waveInGetNumDevs();
 [DllImport("winmm.dll")]static extern uint waveInGetID(IntPtr handle,out uint id);
 [DllImport("winmm.dll",EntryPoint="waveInMessage")]static extern uint QuerySize(IntPtr index,uint message,out uint size,UIntPtr unused);
 [DllImport("winmm.dll",EntryPoint="waveInMessage")]static extern uint QueryPath(IntPtr index,uint message,[Out] byte[] buffer,UIntPtr size);
 internal static bool Supported {
  get {
#if HAVE_WAVE_SDK
   return WaveSdk.SizeMessage!=0&&WaveSdk.PathMessage!=0&&WaveSdk.SizeMessage!=WaveSdk.PathMessage;
#else
   return false;
#endif
  }
 }
 static void Guard(){if(!Supported)throw new InvalidOperationException("SDK");}
 public uint Count(){Guard();return waveInGetNumDevs();}
 public uint BoundIndex(IntPtr h){Guard();uint index;if(waveInGetID(h,out index)!=0)throw new IOException("ID");return index;}
 public uint Size(uint index){
#if HAVE_WAVE_SDK
  Guard();uint size;
  if(QuerySize(new IntPtr((long)index),WaveSdk.SizeMessage,out size,UIntPtr.Zero)!=0)throw new IOException("SIZE");
  return size;
#else
  throw new InvalidOperationException("SDK");
#endif
 }
 public void Read(uint index,byte[] path){
#if HAVE_WAVE_SDK
  Guard();
  if(QueryPath(new IntPtr((long)index),WaveSdk.PathMessage,path,new UIntPtr((uint)path.Length))!=0)throw new IOException("PATH");
#else
  throw new InvalidOperationException("SDK");
#endif
 }
}
