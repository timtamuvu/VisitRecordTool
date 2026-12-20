using System;
using System.IO;
using System.Text;
using System.Globalization;
using System.Security.Cryptography;
using System.Text.RegularExpressions;

public sealed partial class VisitSession {
 int holdCount,claimCount;
 readonly System.Collections.Generic.Dictionary<int,string> pendingHashes=new System.Collections.Generic.Dictionary<int,string>();
 void CheckRange(int first,string current){
  string expected;
  if(pendingHashes.TryGetValue(first,out expected)&&expected!=current)throw new InvalidDataException("CHANGED");
 }
 internal string PreserveHold(string folder,int total,int recognized){
  return WriteHold(folder,total,recognized,this);
 }
 string checkpoint;
 static string Chain(string prev,string text){
  using(var sha=SHA256.Create())return Convert.ToBase64String(sha.ComputeHash(Encoding.UTF8.GetBytes(prev+"|"+text)));
 }
 string Ticket(){return string.Format(CultureInfo.InvariantCulture,"H1|{0}|{1}|{2}|{3}|{4}",next,offset,transcribed,recognizedBytes,checkpoint);}
 internal static void MarkHeld(string folder,int total,int recognized){
  WriteHold(folder,total,recognized,null);
 }
 static string WriteHold(string folder,int total,int recognized,VisitSession previous){
  var session=ReopenStopped(folder);
  if(session.DraftReady||session.offset!=total||session.recognizedBytes!=recognized||session.holdCount!=session.claimCount||session.holdCount>=1000)throw new InvalidDataException("STATE");
  using(session.store.RecognitionLease()){
   if(previous!=null){
    if(previous.next!=session.next||previous.transcribed!=session.transcribed||previous.offset!=total||previous.recognizedBytes!=recognized)throw new InvalidDataException("POSITION");
    foreach(var pair in session.pendingHashes)previous.CheckRange(pair.Key,pair.Value);
    if(previous.deferredPacket!=null&&session.pendingHashes[session.transcribed]!=previous.deferredPacket)throw new InvalidDataException("CHANGED");
   }
   session.store.Save(Key("hold-",session.holdCount),Encoding.ASCII.GetBytes(session.Ticket()));
   session.holdCount++;
   return session.ResumeIdentity;
  }
 }
 internal static VisitSession Claim(string folder,int expectedTotal,int expectedRecognized,Action prepare=null){
  return ClaimChecked(folder,expectedTotal,expectedRecognized,prepare,null);
 }
 internal sealed class ResumeMismatch:IOException {
  internal ResumeMismatch():base("保存内容が照合時と一致しません。文字起こしを開始していません。記録を残して管理担当にご相談ください。"){}
 }
 internal string ResumeIdentity{get{return Ticket()+"|"+holdCount.ToString(CultureInfo.InvariantCulture);}}
 internal static VisitSession ClaimChecked(string folder,int expectedTotal,int expectedRecognized,Action prepare,string expectedIdentity){
  // Preparation may wait for resources. Never consume a ticket on the
  // strength of a check performed before that wait.
  Action<VisitSession> validate=session=>{
   if(session.holdCount!=session.claimCount+1||session.DraftReady||expectedTotal!=session.offset||expectedRecognized!=session.recognizedBytes)throw new InvalidDataException("NOT_HELD");
   if(expectedIdentity!=null&&session.ResumeIdentity!=expectedIdentity)throw new ResumeMismatch();
   session.store.RequireUncommitted(Key("claim-",session.claimCount));
  };
  if(prepare!=null){
   VerifyStoppedCore(folder,null,null,default(System.Threading.CancellationToken),false,session=>{
    validate(session);
    expectedIdentity=session.ResumeIdentity;
    prepare();
   });
  }
  return VerifyStoppedCore(folder,null,null,default(System.Threading.CancellationToken),false,session=>{
   validate(session);
   session.store.Save(Key("claim-",session.claimCount),Encoding.ASCII.GetBytes(session.Ticket()));
  });
 }
 bool incompleteClaim;
 public bool HasPendingRecognition{get{return holdCount==claimCount+1&&!DraftReady;}}
 VisitSession(VisitStore verified){store=verified;}
 public int TotalBytes {get{lock(gate)return offset;}}
 public bool DraftReady { get {lock(gate)return closed&&!failed&&!busy&&transcribed==next&&recognizedBytes==offset;} }
 static int Number(string value){
  int n;
  if(!int.TryParse(value,NumberStyles.None,CultureInfo.InvariantCulture,out n)||n.ToString(CultureInfo.InvariantCulture)!=value)throw new InvalidDataException("NUMBER");
  return n;
 }
 // One flag per millisecond, reused across groups. Blocks can end between milliseconds.
 sealed class SignalMap {
  readonly bool[] present=new bool[Group*5000];
  int length;
  internal bool Any{get;private set;}
  internal void Reset(){Array.Clear(present,0,(length+31)/32);length=0;Any=false;}
  internal void Add(byte[] pcm){
   if(pcm.Length>present.Length*32-length)throw new InvalidDataException("BLOCK");
   int i=0;
   while(i<pcm.Length){
    int ms=(length+i)/32;
    int end=Math.Min(pcm.Length,(ms+1)*32-length);
    if(!present[ms]){
     while(i<end&&pcm[i]==0)i++;
     if(i<end){present[ms]=true;Any=true;}
    }
    i=end;
   }
   length+=pcm.Length;
  }
  internal bool HasSignal(int from,int until){
   if(from<0||from>=until||until>length)throw new InvalidDataException("TIME");
   return Array.IndexOf(present,true,from/32,(until+31)/32-from/32)>=0;
  }
 }
 static void VerifyRows(string stage,string header,int start,int size,bool final,SignalMap signal,Action<int> silentLegacy=null){
  bool requireSignal=stage.StartsWith("V3|",StringComparison.Ordinal);
  if(requireSignal)header="V3|"+header.Substring(3);
  if(!stage.StartsWith(header,StringComparison.Ordinal)||!stage.EndsWith("\n",StringComparison.Ordinal))throw new InvalidDataException("STAGE");
  int last=start-1;
  string[] rows=stage.Substring(header.Length).Split('\n');
  for(int i=0;i<rows.Length-1;i++){
   string[] f=rows[i].Split('\t');
   if(f.Length!=4||String.IsNullOrWhiteSpace(f[3])||f[3].IndexOfAny(new[]{'\r','\0','\uFFFD'})>=0)throw new InvalidDataException("ROW");
   int a=Number(f[0]),b=Number(f[1]);
   if(f[2]=="ZERO_PCM"){
    if(signal.Any||rows.Length!=2||a!=start||b!=start+size||f[3]!="-")throw new InvalidDataException("ZERO_PCM");
    return;
   }
   if(f[2]=="NO_TEXT"){
    if(!final||start==0||size>64000||rows.Length!=2||a!=start||b!=start+size||f[3]!="-")throw new InvalidDataException("TAIL");
    return;
   }
   if(a<start||a<last||b<=a||b>start+size||(a-start)%32!=0||
     (f[2]=="CHECK_END"?b!=start+size:f[2]=="ZERO_SPAN"?b!=start+size&&(b-start)%32!=0:f[2]!="OK"||(b-start)%32!=0))throw new InvalidDataException("TIME");
   if(f[2]=="ZERO_SPAN"){
    if(signal.HasSignal(a-start,b-start))throw new InvalidDataException("ZERO_SPAN");
   }else if(!signal.HasSignal(a-start,b-start)){
    if(requireSignal)throw new InvalidDataException("NO_SIGNAL");
    if(silentLegacy!=null)silentLegacy(i);
   }
   last=a;
  }
  if(last<start)throw new InvalidDataException("EMPTY");
 }
 // Read-only verification. No microphone or recognition is started here.
 // A missing end marker never proves the original duration or permits transcription.
 internal static bool UnclosedCandidate(string folder){
  if(!File.Exists(Path.Combine(folder,"capture.dpapi"))||!File.Exists(Path.Combine(folder,"sound-000000.dpapi"))||
     File.Exists(Path.Combine(folder,"complete.dpapi"))||File.Exists(Path.Combine(folder,"interrupted.dpapi")))return false;
  try{using(new VisitStore(folder).CaptureLease())return true;}catch{return false;}
 }
 internal static int VerifyUnclosed(string folder,Action<int,byte[]> read=null,System.Threading.CancellationToken cancel=default(System.Threading.CancellationToken)){
  return InspectUnclosed(folder,read,cancel).Item1;
 }
 internal static Tuple<int,int,string> InspectUnclosed(string folder,Action<int,byte[]> read=null,System.Threading.CancellationToken cancel=default(System.Threading.CancellationToken)){
  cancel.ThrowIfCancellationRequested();
  var s=new VisitStore(folder);
  if(!UnclosedCandidate(folder)||s.ReadText("source")!="PCM16LE|16000|1")throw new InvalidDataException();
  var version=s.Load("capture");
  if(!((version.Length==1&&version[0]==1)||(version.Length==17&&version[0]==2)))throw new InvalidDataException();
  using(s.CaptureLease())
  using(s.RecognitionLease()){
   int blocks=0,stages=0;
   foreach(string path in Directory.EnumerateFileSystemEntries(folder)){
    cancel.ThrowIfCancellationRequested();
    if((File.GetAttributes(path)&(FileAttributes.Directory|FileAttributes.ReparsePoint))!=0)throw new InvalidDataException();
    string n=Path.GetFileName(path);
    if(n=="source.dpapi"||n=="capture.dpapi")continue;
    if(Regex.IsMatch(n,@"^sound-[0-9]{6}\.dpapi\z"))blocks++;
    else if(Regex.IsMatch(n,@"^stage-[0-9]{6}\.dpapi\z"))stages++;
    else if(!n.EndsWith(".partial",StringComparison.Ordinal))throw new InvalidDataException();
   }
   if(blocks<1||blocks>1000000)throw new InvalidDataException();
   if(stages>blocks/Group)throw new InvalidDataException("STAGE_COUNT");
   int position=0,matched=0;
   string proof="PCM2";
   var signal=new SignalMap();
   using(var sha=SHA256.Create()){

   for(int i=0;i<blocks;i++){
    cancel.ThrowIfCancellationRequested();
    var data=s.Load(Key("sound-",i));
    try{
     if(data.Length<2||data.Length%2!=0||data.Length>160000||data.Length>MaxDrainedBytes-position)throw new InvalidDataException();
     proof=Chain(proof,AudioHash(data));
     if(i/Group<stages){
      if(i%Group==0)signal.Reset();
      signal.Add(data);
      sha.TransformBlock(data,0,data.Length,null,0);
      if((i+1)%Group==0){
       sha.TransformFinalBlock(new byte[0],0,0);
       int first=i+1-Group,end=position+data.Length;
       string header=String.Format(CultureInfo.InvariantCulture,"V2|{0}|{1}|{2}|{3}|{4}\n",first,Group,matched,end-matched,BitConverter.ToString(sha.Hash).Replace("-",""));
       VerifyRows(s.ReadText(Key("stage-",first)),header,matched,end-matched,false,signal);
       matched=end;
       sha.Initialize();
      }
     }
     if(read!=null)read(position,data);
     cancel.ThrowIfCancellationRequested();
     position+=data.Length;
    }finally{Array.Clear(data,0,data.Length);}
   }
   }
   return Tuple.Create(position,matched,proof);
  }
 }
 internal static int VerifyInterrupted(string folder,Action<int,byte[]> read=null,System.Threading.CancellationToken cancel=default(System.Threading.CancellationToken)){
  return InspectInterruptedSnapshot(folder,read,cancel).Item1;
 }
 internal static Tuple<int,int,string> InspectInterruptedSnapshot(string folder,Action<int,byte[]> read=null,System.Threading.CancellationToken cancel=default(System.Threading.CancellationToken)){
  cancel.ThrowIfCancellationRequested();
  var s=new VisitStore(folder);
  if(s.ReadText("source")!="PCM16LE|16000|1")throw new InvalidDataException();
  using(s.RecognitionLease()){
   string[] fields=s.ReadText("interrupted").Split('|');
   bool reasoned=fields.Length==5&&fields[0]=="I3"&&(fields[4]=="STOP"||fields[4]=="INPUT");
   bool bound=reasoned||(fields.Length==4&&fields[0]=="I2");
   string receipt="PCM2";
   if(!bound&&(fields.Length!=3||fields[0]!="I1"))throw new InvalidDataException();
   int blocks=Number(fields[1]),total=Number(fields[2]);
   if(total<2||total>MaxDrainedBytes||blocks<1||blocks>1000000||blocks>total/2)throw new InvalidDataException();
   int sounds=0;
   foreach(string path in Directory.EnumerateFileSystemEntries(folder)){
    cancel.ThrowIfCancellationRequested();
    var name=Path.GetFileName(path);
    if(name=="capture.dpapi"||name=="interrupted.dpapi"||name=="source.dpapi")continue;
    if(Regex.IsMatch(name,@"^sound-[0-9]{6}\.dpapi\z")){
     if((File.GetAttributes(path)&FileAttributes.Directory)==0)sounds++;
    }else if(!Regex.IsMatch(name,@"^stage-[0-9]{6}\.dpapi\z")&&!name.EndsWith(".partial",StringComparison.Ordinal))throw new InvalidDataException();
   }
   if(sounds!=blocks)throw new InvalidDataException();
   int position=0;
   for(int i=0;i<blocks;i++){
    cancel.ThrowIfCancellationRequested();
    var data=s.Load(Key("sound-",i));
    try{
     if(data.Length<2||data.Length%2!=0||data.Length>160000||data.Length>total-position)throw new InvalidDataException();
     receipt=Chain(receipt,AudioHash(data));
     if(read!=null)read(position,data);
     cancel.ThrowIfCancellationRequested();
     position+=data.Length;
    }finally{Array.Clear(data,0,data.Length);}
   }
   if(bound&&receipt!=fields[3])throw new InvalidDataException("CHANGED");
   if(position!=total)throw new InvalidDataException();
   return Tuple.Create(total,blocks,reasoned?fields[4]+"|"+receipt:receipt);
  }
 }
 public static VisitSession ReopenStopped(string folder){return VerifyStopped(folder,null);}
 internal static bool DraftFragment(string name){
  return Regex.IsMatch(name,@"\A(?:draft|spare)-[0-9a-f]{32}\.dpapi\.[0-9a-f]{32}\.partial\z");
 }
 internal bool HasDraftFragment{get;private set;}
 internal static Tuple<int,int,string> InspectCurrentStopped(string folder,string expected){
  var session=VerifyStoppedCore(folder,null,null,default(System.Threading.CancellationToken),true);
  if(!session.ReceiptVerified||session.audioProof!=expected||session.DraftReady||(session.HasPendingRecognition&&!session.incompleteClaim))throw new InvalidDataException("NOT_CURRENT");
  return Tuple.Create(session.TotalBytes,session.RecognizedBytes,session.checkpoint);
 }
 internal static bool MissingStages(string folder){
  if(!File.Exists(Path.Combine(folder,"complete.dpapi")))return false;
  int blocks=Directory.GetFiles(folder,"sound-*.dpapi").Length;
  return blocks>0&&Directory.GetFiles(folder,"stage-*.dpapi").Length<(blocks+Group-1)/Group;
 }
 internal static VisitSession VerifyStopped(string folder,Action<string> verified,Action<int,byte[]> read=null,System.Threading.CancellationToken cancel=default(System.Threading.CancellationToken)){
  return VerifyStoppedCore(folder,verified,read,cancel,false);
 }
 // Never expose a writable session from the inspection-only route.
 internal static Tuple<int,int> InspectStopped(string folder,Action<int,byte[]> read=null,System.Threading.CancellationToken cancel=default(System.Threading.CancellationToken)){
  var current=InspectStoppedSnapshot(folder,read,cancel);return Tuple.Create(current.Item1,current.Item2);
 }
 internal static Tuple<int,int,string> InspectStoppedSnapshot(string folder,Action<int,byte[]> read=null,System.Threading.CancellationToken cancel=default(System.Threading.CancellationToken)){
  var session=VerifyStoppedCore(folder,null,read,cancel,true);
  if(session.DraftReady||(session.HasPendingRecognition&&!session.incompleteClaim))throw new InvalidDataException("NOT_INCOMPLETE");
  return Tuple.Create(session.TotalBytes,session.RecognizedBytes,session.checkpoint);
 }
 internal static void VerifyForSave(string folder,Action<string> stage,Action commit){
  VerifyStoppedCore(folder,stage,null,default(System.Threading.CancellationToken),false,session=>{
   if(!session.DraftReady)throw new InvalidDataException("NOT_READY");
   commit();
  });
 }
 internal static VisitSession VerifyForReview(string folder,Action<string> stage,Action<int> silentLegacy,System.Threading.CancellationToken cancel){
  return VerifyStoppedCore(folder,stage,null,cancel,false,null,silentLegacy);
 }
 static VisitSession VerifyStoppedCore(string folder,Action<string> verified,Action<int,byte[]> read,System.Threading.CancellationToken cancel,bool inspect,Action<VisitSession> underLease=null,Action<int> silentLegacy=null){
  var s=new VisitStore(folder);
  if(s.ReadText("source")!="PCM16LE|16000|1")throw new InvalidDataException("SOURCE");
  using(s.RecognitionLease()){
   string[] end=s.ReadText("complete").Split('|');
   bool bound=end.Length==4&&end[0]=="C2";
   if(!bound&&end.Length!=2)throw new InvalidDataException("DRAIN");
   string receipt="PCM2";
   int blocks=Number(end[bound?1:0]),total=Number(end[bound?2:1]);
   if(blocks<1||blocks>1000000||total<2||total>MaxDrainedBytes||total%2!=0||blocks>total/2)throw new InvalidDataException("LIMIT");
   int sounds=0,stages=0,docs=0,holds=0,claims=0;
   string unfinished=null;
   bool draftFragment=false;
   string proof="V1";
   foreach(string path in Directory.EnumerateFileSystemEntries(folder)){
    if((File.GetAttributes(path)&(FileAttributes.Directory|FileAttributes.ReparsePoint))!=0)throw new IOException("LAYOUT");
    string n=Path.GetFileName(path);
    if(n=="capture.dpapi"||n=="source.dpapi"||n=="complete.dpapi")continue;
    if(Regex.IsMatch(n,@"^sound-[0-9]{6}\.dpapi\z"))sounds++;
    else if(Regex.IsMatch(n,@"^stage-[0-9]{6}\.dpapi\z"))stages++;
    else if(Regex.IsMatch(n,@"^(draft|spare|record)-[0-9a-f]{32}\.dpapi\z"))docs++;
    else if(Regex.IsMatch(n,@"^hold-[0-9]{6}\.dpapi\z"))holds++;
    else if(Regex.IsMatch(n,@"^claim-[0-9]{6}\.dpapi\z"))claims++;
    else if(!inspect&&verified!=null&&DraftFragment(n)&&!File.Exists(Path.Combine(folder,n.Substring(0,n.IndexOf(".dpapi.",StringComparison.Ordinal)+6))))draftFragment=true;
    else if(inspect&&unfinished==null&&Regex.IsMatch(n,@"^(?:stage|hold|claim)-[0-9]{6}\.dpapi\.[0-9a-f]{32}\.partial\z"))unfinished=n;
    else throw new IOException("UNRESOLVED");
   }
   if(sounds!=blocks||stages>(blocks+Group-1)/Group)throw new InvalidDataException("COUNT");
   bool claimFragment=unfinished!=null&&unfinished.StartsWith("claim-",StringComparison.Ordinal);
   if(unfinished!=null){
    // Inspection only. Never read a partial ticket or count it as permission to resume.
    bool ticket=unfinished.StartsWith("hold-",StringComparison.Ordinal);
    string expected=claimFragment?Key("claim-",claims):ticket?Key("hold-",holds):Key("stage-",stages*Group);
    if((claimFragment?holds!=claims+1||!bound:holds!=claims)||stages*Group>=blocks||(ticket&&(!bound||holds>=1000))||
       !unfinished.StartsWith(expected+".",StringComparison.Ordinal))throw new IOException("UNRESOLVED");
   }
   if(holds>1000||claims>holds||holds-claims>1)throw new InvalidDataException("JOURNAL");
   string lastHold=null;
   for(int k=0;k<holds;k++){
    lastHold=s.ReadText(Key("hold-",k));
    if(k<claims&&s.ReadText(Key("claim-",k))!=lastHold)throw new InvalidDataException("CLAIM");
   }
   var result=new VisitSession(s);
   int position=0,done=0,bytes=0;
   var signal=new SignalMap();
   for(int i=0;i<blocks;i+=Group){
    int count=Math.Min(Group,blocks-i),start=position;
    using(var sha=SHA256.Create()){
     signal.Reset();
     for(int j=0;j<count;j++){
      cancel.ThrowIfCancellationRequested();
      byte[] part=s.Load(Key("sound-",i+j));
      try{
       if(part.Length==0||part.Length>160000||part.Length%2!=0||part.Length>total-position)throw new InvalidDataException("BLOCK");
       if(bound)receipt=Chain(receipt,AudioHash(part));
       if(read!=null)read(position,part);
       if(i/Group<stages)signal.Add(part);
       sha.TransformBlock(part,0,part.Length,null,0);position+=part.Length;
      }finally{Array.Clear(part,0,part.Length);}
     }
     sha.TransformFinalBlock(new byte[0],0,0);
     proof=Chain(proof,Convert.ToBase64String(sha.Hash));
     if(i/Group<stages){
      string header=String.Format(CultureInfo.InvariantCulture,"V2|{0}|{1}|{2}|{3}|{4}\n",i,count,start,position-start,BitConverter.ToString(sha.Hash).Replace("-",""));
      var text=s.ReadText(Key("stage-",i));
      VerifyRows(text,header,start,position-start,i+count==blocks,signal,silentLegacy);
      proof=Chain(proof,text);
      if(verified!=null)verified(text);
      done=i+count;bytes=position;
     }else result.pendingHashes.Add(i,BitConverter.ToString(sha.Hash).Replace("-",""));
    }
   }
   if(bound&&receipt!=end[3])throw new InvalidDataException("CHANGED");
   if(bound)result.audioProof=receipt;
   result.ReceiptVerified=bound;
   if(position!=total||((docs!=0||draftFragment)&&done!=blocks))throw new InvalidDataException("INCOMPLETE");
   result.HasDraftFragment=draftFragment;result.next=blocks;result.offset=total;
   result.transcribed=done;result.recognizedBytes=bytes;result.closed=true;
   result.incompleteClaim=claimFragment;result.holdCount=holds;result.claimCount=claims;result.checkpoint=proof;
   if(holds>claims&&(result.DraftReady||result.Ticket()!=lastHold))throw new InvalidDataException("STALE");
   if(underLease!=null)underLease(result);
   return result;
  }
 }
}












