using System;
using System.IO;
using System.Threading;
using System.Diagnostics;
using System.Linq;

public interface IWaveWatch {
 bool Attach(IntPtr window);
 void Detach();
 bool Watching {get;}
}
public interface IWaveIdentity {
 // Snapshot order must be identical to the device list. Keys must never be displayed or logged.
 string[] EndpointKeys();
 bool IsBoundTo(string endpoint);
 void StartBound(string endpoint);
}
public interface IWaveBacklog {bool NoFreeInput{get;}}
internal sealed class WaveCapacityLost:IOException {}
public interface IWavePort {
 bool Available { get; }
 bool Released { get; }
 bool Healthy { get; }
 string[] Devices();
 void Open(int index);
 byte[] Next();
 void Stop();
 void Reset();
 int Count { get; }
 byte[] Take(int ordinal);
 void Release();
}
public sealed class VisitInputSelection {
 readonly IWavePort port;
 readonly Func<bool> permitted;
 string[] names,keys;
 int epoch,deviceRevision;
 public void DeviceChanged(){Interlocked.Increment(ref deviceRevision);Clear();}
 int Revision{get{return Volatile.Read(ref deviceRevision);}}
 public VisitInputSelection(IWavePort p,Func<bool> gate){port=p;permitted=gate;}
 internal IWaveWatch Watch{get{return port as IWaveWatch;}}
 internal bool Released{get{return port!=null&&port.Released;}}
 bool Allowed(){return (Watch==null||Watch.Watching)&&port!=null&&permitted!=null&&permitted()&&port.Available&&port.Released;}
 readonly object selectionLock=new object();
 int Invalidate(){
  lock(selectionLock){names=null;keys=null;return Interlocked.Increment(ref epoch);}
 }
 public void Clear(){Invalidate();}
 public string[] List(bool consent){return ListFor(consent,Invalidate());}
 internal Func<string[]> PrepareList(){
  int request=Invalidate();
  return ()=>ListFor(true,request);
 }
 string[] ListFor(bool consent,int request){
  if(request!=Volatile.Read(ref epoch))throw new IOException("CHANGED");
  if(!consent||!Allowed())throw new InvalidOperationException("CONSENT");
  int before=Revision;
  var identity=port as IWaveIdentity;
  if(identity==null)throw new InvalidOperationException("UNIDENTIFIED");
  Action ensureCurrent=()=>{if(request!=Volatile.Read(ref epoch)||before!=Revision)throw new IOException("CHANGED");};
  ensureCurrent();
  var first=(string[])identity.EndpointKeys().Clone();
  ensureCurrent();
  var labels=(string[])port.Devices().Clone();
  ensureCurrent();
  if(first.Length!=labels.Length||!first.SequenceEqual(identity.EndpointKeys())||before!=Revision||!Allowed())throw new IOException("CHANGED");
  lock(selectionLock){ensureCurrent();names=labels;keys=first;}
  return (string[])labels.Clone();
 }
 static bool Unique(string[] list,int i){
  return i>=0&&i<list.Length&&!String.IsNullOrWhiteSpace(list[i])&&
   list.Count(x=>String.Equals(x,list[i],StringComparison.OrdinalIgnoreCase))==1;
 }
 static string DisplayName(string value){
  if(String.IsNullOrWhiteSpace(value))return "";
  try{
   var label=value.Normalize(System.Text.NormalizationForm.FormKC);
   return System.Text.RegularExpressions.Regex.Replace(
    System.Text.RegularExpressions.Regex.Replace(label,@"\p{Cf}","").Trim(),@"\s+"," ");
  }catch(ArgumentException){return "";}
 }
 internal bool Identifiable(int index){
  string[] labels,endpoints;
  lock(selectionLock){labels=names;endpoints=keys;}
  if(labels==null||endpoints==null||!Unique(labels,index)||!Unique(endpoints,index))return false;
  string label=DisplayName(labels[index]);
  if(label.Length==0||System.Text.RegularExpressions.Regex.IsMatch(labels[index],@"[\p{Cc}\p{Cf}]"))return false;
  return labels.Count(x=>String.Equals(DisplayName(x),label,StringComparison.OrdinalIgnoreCase))==1;
 }
 public IVisitInput Select(int index,bool consent){
  int request=Volatile.Read(ref epoch);
  if(!consent||!Allowed()){Clear();throw new InvalidOperationException("SELECT");}
  int generation,revision;
  string[] original,ids;
  lock(selectionLock){
   if(request!=epoch||!Identifiable(index)){Clear();throw new InvalidOperationException("SELECT");}
   generation=Interlocked.Increment(ref epoch);revision=Revision;
   original=names;ids=keys;
  }
  var identity=(IWaveIdentity)port;
  string selected=ids[index];
  int claimed=unchecked(generation+1);
  Func<bool> current=()=>revision==Revision&&Volatile.Read(ref epoch)==claimed;
  return new WaveCapture(port,cancel=>{
   if(generation!=Volatile.Read(ref epoch)||revision!=Revision||!Allowed())throw new InvalidOperationException("STALE");
   lock(selectionLock){
    if(Interlocked.CompareExchange(ref epoch,claimed,generation)!=generation)throw new InvalidOperationException("STALE");
    names=null;keys=null;
   }
   // A device query can outlive cancellation or a device-change message.
   Action requireSelection=()=>{
    if(cancel.WaitOne(0))throw new OperationCanceledException();
    if(!current())throw new IOException("CHANGED");
   };
   requireSelection();
   if(!ids.SequenceEqual(identity.EndpointKeys()))throw new IOException("CHANGED");
   requireSelection();
   if(!original.SequenceEqual(port.Devices()))throw new IOException("CHANGED");
   requireSelection();
   if(!ids.SequenceEqual(identity.EndpointKeys()))throw new IOException("CHANGED");
   requireSelection();
   if(!Allowed()||!current())throw new IOException("CHANGED");
   if(cancel.WaitOne(0))throw new OperationCanceledException();
   try{port.Open(index);}catch(IOException e){throw new WaveOpenFailure(e);}
  },current,()=>identity.IsBoundTo(selected),cancel=>{
   // Open may block. Recheck permission and capacity before starting capture.
   if(!permitted()||!current()||cancel.WaitOne(0))throw new OperationCanceledException();
   var native=port as WindowsWavePort;
   if(native!=null)native.StartChecked(selected,cancel,current);
   else identity.StartBound(selected);
  });
 }
}
internal sealed class WaveOpenFailure:IOException {
 internal WaveOpenFailure(IOException cause):base("OPEN",cause){}
}
internal sealed class WaveRequeueFailure:IOException {
 internal readonly byte[] Received;
 internal WaveRequeueFailure(byte[] received,Exception cause):base("REQUEUE",cause){Received=received;}
}
internal sealed class WaveCapture:IVisitInput {
 internal Action CheckBeforeStart;
 long stopRequested;
 volatile bool stopReturned,stopLate;
 internal void NoteStopRequest(){Interlocked.CompareExchange(ref stopRequested,Stopwatch.GetTimestamp(),0);}
 internal bool StopPending{get{return Interlocked.Read(ref stopRequested)!=0&&!stopReturned;}}
 internal bool StopLate{get{return stopLate;}}
 // Count consecutive zero-valued PCM16 samples. Keep every sample, including silence.
 const int quietSamples=5*16000;
 volatile int silentRun;
 internal bool DigitalSilence{get{return silentRun>=quietSamples;}}
 void ObserveSignal(byte[] pcm){
  int end=pcm.Length;
  while(end>=2&&pcm[end-1]==0&&pcm[end-2]==0)end-=2;
  int trailing=(pcm.Length-end)/2;
  silentRun=end==0?Math.Min(quietSamples,silentRun+trailing):trailing;
 }
 long lastInput;
 volatile bool delayed;
 internal bool InputDelayed{
  get{
   long tick=Interlocked.Read(ref lastInput);
   return delayed||(tick!=0&&Stopwatch.GetTimestamp()-tick>=3L*Stopwatch.Frequency);
  }
 }
 void MarkInput(){Interlocked.Exchange(ref lastInput,Stopwatch.GetTimestamp());}
 static int inUse;
 readonly IWavePort port;
 readonly Action<WaitHandle> open,startBound;
 readonly Func<bool> sameDevice,identityValid;
 int used;
 internal WaveCapture(IWavePort p,Action<WaitHandle> start,Func<bool> same,Func<bool> bound,Action<WaitHandle> startVerified){startBound=startVerified;port=p;open=start;sameDevice=same;identityValid=bound;}
 public int Capture(Action started,Action<int,byte[]> append,WaitHandle stop){
  if(Interlocked.Exchange(ref used,1)!=0||Interlocked.CompareExchange(ref inUse,1,0)!=0)throw new InvalidOperationException("BUSY");
  int offset=0,usedBytes=0;
  byte[] block=new byte[160000];
  bool opened=false,reset=false,writing=false;
  Action flush=()=>{
   if(usedBytes==0)return;
   byte[] data=new byte[usedBytes];Buffer.BlockCopy(block,0,data,0,usedBytes);
   writing=true;
   try{append(offset,data);offset+=usedBytes;usedBytes=0;writing=false;}
   finally{Array.Clear(data,0,data.Length);}
  };
  Action<byte[]> accept=part=>{
   if(part==null)throw new InvalidDataException("PCM");
   try{
    if(part.Length>3200||part.Length%2!=0)throw new InvalidDataException("PCM");
    Buffer.BlockCopy(part,0,block,usedBytes,part.Length);
    usedBytes+=part.Length;
    if(usedBytes==block.Length)flush();
   }finally{Array.Clear(part,0,part.Length);}
  };
  try{
   Action<byte[]> acceptLive=pcm=>{
    // The endpoint can change during Next, including a failed resubmission.
    try{if(!identityValid())throw new IOException("CHANGED");}
    catch{if(pcm!=null)Array.Clear(pcm,0,pcm.Length);throw;}
    if(pcm!=null&&pcm.Length==3200)ObserveSignal(pcm);
    accept(pcm);
   };
   if(stop.WaitOne(0))throw new OperationCanceledException();
   open(stop);opened=true;if(!sameDevice()||!identityValid()||!sameDevice())throw new IOException("CHANGED");
   if(stop.WaitOne(0))throw new OperationCanceledException();
   if(CheckBeforeStart!=null)CheckBeforeStart();
   if(stop.WaitOne(0))throw new OperationCanceledException();
   startBound(stop);started();
   var backlog=port as IWaveBacklog;
   bool saturated=false;
   MarkInput();
   while(!stop.WaitOne(0)&&sameDevice()){
    if(backlog!=null&&backlog.NoFreeInput){saturated=true;break;}
    if(!port.Healthy)throw new IOException("INPUT");
    if(InputDelayed){delayed=true;break;}
    // Device identity checks can block while the remaining buffers fill.
    if(backlog!=null&&backlog.NoFreeInput){saturated=true;break;}
    // Device queries may outlast a stop request. Leave queued data for the stop drain.
    if(stop.WaitOne(0)||!sameDevice())break;
    byte[] part;
    try{part=port.Next();}
    catch(WaveRequeueFailure failure){
     acceptLive(failure.Received);
     throw;
    }
    if(part==null){stop.WaitOne(10);continue;}
    int length=part.Length;acceptLive(part);
    if(length!=3200)throw new IOException("SHORT");
    if(InputDelayed){delayed=true;break;}
    MarkInput();
   }
   bool valid=stop.WaitOne(0)&&sameDevice()&&identityValid()&&port.Healthy&&!InputDelayed;
   if(InputDelayed){delayed=true;valid=false;}
   Interlocked.Exchange(ref lastInput,0);
   if(backlog!=null&&backlog.NoFreeInput)saturated=true;
   bool stopFailed=false;
   NoteStopRequest();
   try{
    port.Stop();
    stopLate=Stopwatch.GetTimestamp()-Interlocked.Read(ref stopRequested)>=3L*Stopwatch.Frequency;
    stopReturned=true;
    if(stopLate)valid=false;
   }
   catch(IOException){stopFailed=true;}
   port.Reset();reset=true;
   // Reset may return additional buffers even after a failed stop. Only
   // recover the contiguous prefix from the same verified device.
   if(stopFailed&&!valid)throw new IOException("STOP");
   // A system-wide device notice vetoes normal completion. The bound handle
   // can still provide a verified interrupted tail after a successful stop.
   Func<bool> drainBound=()=>identityValid()&&(!stopFailed||sameDevice());
   if(!drainBound()||!port.Healthy)throw new IOException("CHANGED");
   int count=port.Count;
   if(count<1||count>64)throw new IOException("RING");
   bool tail=false;
   for(int i=0;i<count;i++){
    byte[] part=port.Take(i);
    // Do not commit a buffer returned across an endpoint change.
    try{if(!drainBound())throw new IOException("CHANGED");}
    catch{if(part!=null)Array.Clear(part,0,part.Length);throw;}
    if(part==null||(tail&&part.Length>0)){
     if(part!=null)Array.Clear(part,0,part.Length);
     throw new IOException("GAP");
    }
    if(part.Length<3200)tail=true;
    accept(part);
   }
   flush();
   if(saturated||(backlog!=null&&!tail))throw new WaveCapacityLost();
   if(stopFailed)throw new IOException("STOP");
   if(!valid||!identityValid()||!port.Healthy||port.Count!=count||offset==0)throw new IOException("UNVERIFIED");
   opened=false;port.Release();
   if(!port.Released||!sameDevice())throw new IOException("CHANGED");
   return offset;
  }finally{
   try{
    if(opened){
     try{if(!reset)port.Reset();}
     finally{try{port.Release();}finally{if(!writing)flush();}}
    }
   }finally{
    Array.Clear(block,0,block.Length);
    if(port.Released)Interlocked.Exchange(ref inUse,0);
   }
  }
 }
}






