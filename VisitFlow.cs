using System;
using System.IO;
using System.Threading;
using System.Threading.Tasks;

// Capture must serialize callbacks and return the drained PCM byte count only after release.
public interface IVisitInput {
 int Capture(Action started, Action<int,byte[]> append, WaitHandle stopRequested);
}
public sealed class VisitFlow {
 internal sealed class OtherJob:IOException {
  internal OtherJob():base("別の録音または文字起こしが進行中です。終了後に再度お試しください。"){}
 }
 // The existence of this session-local handle is the lease. No thread ownership or stale lock file.
 internal static Mutex EnterJob(){
  bool created;
  var handle=new Mutex(false,@"Local\VisitRecordTool.CaptureAndRecognition.V1",out created);
  if(created)return handle;
  handle.Dispose();throw new OtherJob();
 }
 readonly string folder;
 internal string InterruptedProof{get;private set;}
 string stoppedProof;
 internal string FailedTranscriptProof{get{return StopVerified&&recognitionFailed&&!held&&recognized<saved?stoppedProof:null;}}
 internal string InterruptedFolder{get{return (broken&&saved>0)||FailedTranscriptProof!=null?folder:null;}}
 readonly IVisitInput input;
 readonly Func<CancellationToken,IVisitRecognizer> create;
 readonly CancellationTokenSource cancelled=new CancellationTokenSource();
 readonly ManualResetEvent stop=new ManualResetEvent(false);
 readonly AutoResetEvent update=new AutoResetEvent(false);
 readonly object control=new object();
 int started,requested;
 volatile bool held,stoppedClean;
 Task<VisitDraft> current;
 string heldIdentity;
 public bool CanResume{get{lock(control)return held&&heldIdentity!=null&&stoppedClean&&!broken&&current!=null&&current.IsCompleted;}}
 internal sealed class ResumePointFailure:IOException{
  internal ResumePointFailure():base("再開位置の照合または保存ができません。再試行せず、記録を残して管理担当にご相談ください。"){}
 }
 string SaveResumePoint(VisitSession session){
  try{return session.PreserveHold(folder,saved,recognized);}
  catch(Exception ex){
   if(!(ex is IOException||ex is UnauthorizedAccessException||ex is InvalidDataException||ex is System.Security.Cryptography.CryptographicException))throw;
   throw new ResumePointFailure();
  }
 }
 internal bool ResumeSpaceHeld {get;private set;}
 public Task<VisitDraft> Resume(){
  lock(control){
   if(!CanResume)throw new InvalidOperationException("NOT_HELD");
   ResumeSpaceHeld=false;held=false;recognitionFailed=false;capacityHold=false;CapacityDetail="";prepareFailed=false;
   current=Task.Run(new Func<VisitDraft>(ResumeOnly));return current;
  }
 }
 // A constructor failure must never consume the durable resume ticket.
 static IVisitRecognizer Prepare(Func<CancellationToken,IVisitRecognizer> factory,CancellationToken token){
  var engine=factory(token);
  if(engine==null)throw new InvalidOperationException("NO_ENGINE");
   var gate=engine as IResumePreflight;
   try{if(gate!=null)gate.CheckBeforeClaim();}catch{ReleaseEngine(engine);throw;}
  return engine;
 }
 static void ReleaseEngine(IVisitRecognizer engine){var local=engine as LocalWhisper;if(local!=null)local.Dispose();}
 VisitDraft ResumeOnly(){
  try{
   using(EnterJob())
   using(var token=new CancellationTokenSource()){
    IVisitRecognizer engine=null;try{
    var session=VisitSession.ClaimChecked(folder,saved,recognized,()=>{
     try{
      engine=Prepare(create,token.Token);
      RequireResumeSpace(CheckFreeBytes??(()=>VisitApplication.FreeBytes(folder)));
     }
     catch(ResumeStorageHold){ResumeSpaceHeld=true;held=true;throw;}
     catch(RecognitionHeld reason){CapacityDetail=reason.CapacityDetail;capacityHold=reason.LowCapacity;held=true;throw;}
     catch{prepareFailed=true;held=true;throw;}
    },heldIdentity);
    try{
     while(session.RecognizeNext(engine)){
      recognized=session.RecognizedBytes;
      if(recognized<saved){
       try{RequireResumeSpace(CheckFreeBytes??(()=>VisitApplication.FreeBytes(folder)));}
       catch(ResumeStorageHold){
        heldIdentity=SaveResumePoint(session);
        ResumeSpaceHeld=true;held=true;throw;
       }
      }
     }
    }catch(RecognitionHeld reason){heldIdentity=SaveResumePoint(session);CapacityDetail=reason.CapacityDetail;capacityHold=reason.LowCapacity;held=true;throw;}
    if(!session.DraftReady||recognized!=saved)throw new IOException("PENDING");
    }finally{ReleaseEngine(engine);}
   }
   return VisitDraft.Open(folder);
  }catch(OtherJob){held=true;recognitionFailed=true;throw;}
  catch{recognitionFailed=true;throw;}
 }
 volatile bool ended,broken,recognitionFailed,active;
 volatile int saved,recognized;
 int savedBlocks,readyBytes;
 internal bool Progress(out int total,out int ready,out int done){
  lock(control){
   total=saved;ready=readyBytes;done=recognized;
   return done>=0&&done<=ready&&ready<=total;
  }
 }
 public int ProtectedBytes{get{return saved;}}
 public int RecognizedBytes{get{return recognized;}}
 public bool Active{get{return active;}}
 internal bool DigitalSilence{get{var wave=input as WaveCapture;return wave!=null&&wave.DigitalSilence;}}
 internal bool InputDelayed{get{var wave=input as WaveCapture;return wave!=null&&wave.InputDelayed;}}
 internal bool StopPending{get{var wave=input as WaveCapture;return wave!=null&&wave.StopPending;}}
 internal bool StopLate{get{var wave=input as WaveCapture;return wave!=null&&wave.StopLate;}}
 public bool Stopping{get{return requested!=0;}}
 volatile bool waitingForCapacity;
 volatile bool capacityHold,prepareFailed;
 internal bool PrepareFailed{get{return prepareFailed;}}
 internal bool HeldDuringCapture{get{return held&&active&&!broken;}}
 internal volatile string CapacityDetail="";
 internal bool CapacityHold{get{return capacityHold;}}
 public bool WaitingForCapacity{get{return waitingForCapacity;}}
 volatile string failureCode="";
 public string FailureCode{get{return failureCode;}}
 static string Classify(string phase,Exception error){
  if(phase!="R03")return phase;
  if(error is TimeoutException)return "R31";
  if(error is OperationCanceledException)return "R32";
  if(error is System.ComponentModel.Win32Exception)return "R33";
  if(error is IOException){
   switch(error.Message){
    case "ENGINE_STOP":return "R34";
    case "ENGINE_EXIT":return "R35";
    case "STOP_UNKNOWN":return "R36";
   }
  }
  return "R03";
 }
 public bool RecognitionFailed{get{return recognitionFailed;}}
 public bool Ended{get{return ended;}}
 volatile bool inputFull;
 public bool InputFull{get{return inputFull;}}
 public bool Interrupted{get{return broken;}}
 public VisitFlow(string path,IVisitInput source,Func<CancellationToken,IVisitRecognizer> factory){
  if(source==null||factory==null)throw new ArgumentNullException();
  folder=Path.GetFullPath(path);input=source;create=factory;
 }
 internal Action BeforeCapture;
 internal bool InputStarted {get;private set;}
 internal bool StartedDuringCancellation {get;private set;}
 internal Func<long> CheckFreeBytes;
 internal const int LessThanOneBlock=5;
 volatile int storageState;
 internal int StorageState{get{return storageState;}}
 void CheckRemaining(){
  if(CheckFreeBytes==null||Stopping)return;
  long free;
  try{free=CheckFreeBytes();}catch{free=-1;}
  long required=VisitSession.MaxDrainedBytes-(long)saved+64L*1048576;
  storageState=free<0?1:free<160000L?LessThanOneBlock:free<required?2:0;
 }
 void WriteAudio(Action write){
  try{write();}
  catch{storageState=3;throw;}
 }
 volatile bool markerRetained;
 public bool MarkerRetained{get{return markerRetained;}}
 volatile bool limitStop;
 internal bool StopVerified{get{return stoppedClean&&!broken;}}
 public bool LimitStop{get{return limitStop;}}
 volatile bool preparationCancelled;
 internal bool PreparationCancelled{get{return preparationCancelled;}}
 internal bool CancelPreparation(){
  lock(control){
   if(active||ended||broken||requested!=0||started==0)return false;
   preparationCancelled=true;requested=1;stop.Set();return true;
  }
 }
 public bool RequestStop(){return RequestStop(false);}
 bool RequestStop(bool limit){
  lock(control){
   if(!active||ended||requested!=0)return false;
   var wave=input as WaveCapture;
   if(wave!=null)wave.NoteStopRequest();
   limitStop=limit;requested=1;stop.Set();return true;
  }
 }
 public static Task<VisitDraft> ResumeSaved(string folder,int expectedTotal,int expectedRecognized,Func<CancellationToken,IVisitRecognizer> createEngine){
  return ResumeTracked(folder,expectedTotal,expectedRecognized,createEngine,null);
 }
 internal sealed class ResumeStorageHold:IOException {
  internal ResumeStorageHold(bool unknown):base(unknown?"保存先の空きを確認できません。":"保存先の空きがありません。"){}
 }
 static void RequireResumeSpace(Func<long> measure){
  long free;
  try{free=measure();}catch{free=-1;}
  if(free<=0)throw new ResumeStorageHold(free<0);
 }
 internal sealed class ResumeProgress {
  internal Func<string,long> Space=VisitApplication.FreeBytes;
  internal volatile int SavedBytes=-1;
 }
 internal static Task<VisitDraft> ResumeTracked(string folder,int expectedTotal,int expectedRecognized,Func<CancellationToken,IVisitRecognizer> createEngine,ResumeProgress progress,string expectedIdentity=null){
  if(createEngine==null)throw new ArgumentNullException();
  return Task.Run(new Func<VisitDraft>(()=>{
   using(EnterJob())
   using(var cancel=new CancellationTokenSource()){
    IVisitRecognizer engine=null;try{
    var session=VisitSession.ClaimChecked(folder,expectedTotal,expectedRecognized,()=>{
     engine=Prepare(createEngine,cancel.Token);
     RequireResumeSpace(()=>progress==null?VisitApplication.FreeBytes(folder):progress.Space(folder));
    },expectedIdentity);
    try{
     if(progress!=null)progress.SavedBytes=session.RecognizedBytes;
     while(session.RecognizeNext(engine)){
      if(progress!=null)progress.SavedBytes=session.RecognizedBytes;
      if(session.RecognizedBytes<session.TotalBytes){
       try{RequireResumeSpace(()=>progress==null?VisitApplication.FreeBytes(folder):progress.Space(folder));}
       catch(ResumeStorageHold){
        session.PreserveHold(folder,session.TotalBytes,session.RecognizedBytes);throw;
       }
      }
     }
    }catch(RecognitionHeld){
     session.PreserveHold(folder,session.TotalBytes,session.RecognizedBytes);throw;
    }
    if(!session.DraftReady)throw new IOException("PENDING");
    }finally{ReleaseEngine(engine);}
   }
   return VisitDraft.Open(folder);
  }));
 }
 public Task<VisitDraft> Start(){
  if(Interlocked.Exchange(ref started,1)!=0)throw new InvalidOperationException("ALREADY_STARTED");
  lock(control){current=Task.Run(new Func<VisitDraft>(Run));return current;}
 }
 VisitDraft Run(){
  Task consumer=null;
  FileStream captureLease=null;
  Mutex jobLease=null;
  IVisitRecognizer engine=null;
  try{
   jobLease=EnterJob();
   try{VisitStore.Probe();}catch(System.Security.Cryptography.CryptographicException){throw new VisitApplication.StorageHold();}
   engine=create(cancelled.Token);
   if(engine==null)throw new InvalidOperationException("NO_ENGINE");
   if(BeforeCapture!=null)BeforeCapture();
   if(preparationCancelled)throw new OperationCanceledException();
   VisitSession session;
   VisitStore owner;
   var marker=new byte[17];marker[0]=2;
   try{
    session=new VisitSession(folder);
    owner=new VisitStore(folder);
   Buffer.BlockCopy(Guid.NewGuid().ToByteArray(),0,marker,1,16);
   owner.Save("capture",marker);
   captureLease=owner.CaptureLease();
   }catch(IOException){throw new VisitApplication.StorageHold();}
   catch(UnauthorizedAccessException){throw new VisitApplication.StorageHold();}
   catch(System.Security.SecurityException){throw new VisitApplication.StorageHold();}
   catch(System.Security.Cryptography.CryptographicException){throw new VisitApplication.StorageHold();}
   consumer=Task.Run(()=>{
    try{
     int retries=0;
     while(!cancelled.IsCancellationRequested){
      bool drained=ended;
      try{
       if(session.RecognizeNext(engine)){recognized=session.RecognizedBytes;retries=0;continue;}
      }catch(RecognitionHeld pause){
       if(!pause.LowCapacity||!active||ended||broken||Stopping||retries>=3)throw;
       waitingForCapacity=true;
       try{
        int delay=2000<<retries++;
        if(WaitHandle.WaitAny(new WaitHandle[]{stop,cancelled.Token.WaitHandle},delay)!=WaitHandle.WaitTimeout||!active||ended||broken)throw;
       }finally{waitingForCapacity=false;}
       continue;
      }
      if(drained)return;
      update.WaitOne();
     }
    }catch(RecognitionHeld reason){CapacityDetail=reason.CapacityDetail;capacityHold=reason.LowCapacity;held=true;recognitionFailed=true;}catch(Exception error){failureCode=Classify(session.RecognitionPhase,error);recognitionFailed=true;}
   });
   try{
    int received=input.Capture(()=>{
     lock(control){
      if(preparationCancelled&&!active&&!ended){
       StartedDuringCancellation=true;
       throw new OperationCanceledException();
      }
      if(active||ended||requested!=0)throw new InvalidOperationException("INPUT");
      InputStarted=true;active=true;
     }
    },(offset,part)=>{
     if(!active||ended)throw new InvalidOperationException("INACTIVE");
     WriteAudio(()=>{
      if(stop.WaitOne(0))session.AppendTail(offset,part);
      else session.Append(offset,part);
     });
     int total=session.TotalBytes;
     lock(control){
      saved=total;
      if(++savedBlocks%VisitSession.Group==0)readyBytes=saved;
     }
     if(saved>=VisitSession.StopBytes)RequestStop(true);else CheckRemaining();
     update.Set();
    },stop);
    lock(control){
     if(!active||requested!=1||received!=saved)throw new InvalidDataException("DRAIN");
     active=false;
    }
    WriteAudio(()=>session.Stop(received,true));
    lock(control){readyBytes=saved;stoppedProof=session.AudioProof;stoppedClean=true;}
   }catch(Exception captureError){
    inputFull=captureError is WaveCapacityLost;
    broken=true;active=false;
    string cause=StopLate?"STOP":InputDelayed?"INPUT":"";
    InterruptedProof=(cause==""?"":cause+"|")+session.AudioProof;
    try{session.MarkInterruptedWithCause(cause);}catch{storageState=4;}
    cancelled.Cancel();throw;
   }finally{ended=true;update.Set();}
   captureLease.Dispose();captureLease=null;
   try{owner.RetireCaptureMarker(marker);}catch{markerRetained=true;}
   consumer.GetAwaiter().GetResult();
   if(held){held=false;heldIdentity=SaveResumePoint(session);held=true;}
   if(recognitionFailed||!session.DraftReady||recognized!=saved)throw new IOException("RECOGNITION_PENDING "+failureCode);
   return VisitDraft.Open(folder);
  }finally{
   lock(control){active=false;ended=true;}
   try{if(consumer!=null&&!consumer.IsCompleted){cancelled.Cancel();update.Set();consumer.Wait();}}
   finally{
    try{if(captureLease!=null)captureLease.Dispose();}
    finally{try{ReleaseEngine(engine);}finally{if(jobLease!=null)jobLease.Dispose();}}
   }
   stop.Dispose();update.Dispose();cancelled.Dispose();
  }
 }
}



















