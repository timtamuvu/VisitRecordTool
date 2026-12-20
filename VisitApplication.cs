using System.Windows.Forms;
using System;
using System.IO;
using System.Threading;


public static class VisitApplication {
 // No command-line, environment variable or saved user choice grants operational approval.
 static bool OperationsReady(){return false;}
 static bool ResourceGate(){return VisitCapacity.Current();}
 static string LocalRoot(){
  string path=Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
  if(String.IsNullOrWhiteSpace(path)||path.StartsWith(@"\\")||!Path.IsPathRooted(path))throw new IOException("PATH");
  return ValidateRoot(Path.Combine(path,"VisitRecordTool","Interviews"));
 }
 internal static string ValidateRoot(string path){
  if(String.IsNullOrWhiteSpace(path)||path.StartsWith(@"\\")||!Path.IsPathRooted(path))throw new IOException("PATH");
  if(new DriveInfo(Path.GetPathRoot(path)).DriveType!=DriveType.Fixed)throw new IOException("DRIVE");
  for(var d=new DirectoryInfo(path);d!=null;d=d.Parent){
   try{var attr=File.GetAttributes(d.FullName);
    if((attr&FileAttributes.ReparsePoint)!=0||(attr&FileAttributes.Directory)==0)throw new IOException("LAYOUT");}
   catch(DirectoryNotFoundException){}
   catch(FileNotFoundException){}
  }
  return path;
 }
 static string Allocate(){
  if(!OperationsReady()||!VisitCapacity.PermitInput())throw new InvalidOperationException();
  string root=LocalRoot();Directory.CreateDirectory(root);
  if(LocalRoot()!=root)throw new IOException("CHANGED");
  string session=Path.Combine(root,Guid.NewGuid().ToString("N"));
  if(Directory.Exists(session))throw new IOException("EXISTS");
  Directory.CreateDirectory(session);return session;
 }
 internal sealed class StorageHold:IOException{
  internal StorageHold(string reason):base(reason){}
  internal StorageHold():base("V710　保護保存を準備できません。録音は開始していません。保存先と書き込み権限を管理担当にご確認ください。"){}
 }
 // Full drained PCM plus room for protected block overhead, transcripts and revisions.
 internal const long RequiredMiB=(VisitSession.MaxDrainedBytes+1048575L)/1048576L+64;
 internal static long FreeBytes(string folder){
  var drive=new DriveInfo(Path.GetPathRoot(Path.GetFullPath(folder)));
  if(drive.DriveType!=DriveType.Fixed)throw new IOException();
  return drive.AvailableFreeSpace;
 }
 public static VisitCaptureForm Compose(IWavePort port,Func<bool> permit,Func<string> allocate,Func<CancellationToken,IVisitRecognizer> engine){
  return ComposeChecked(port,permit,allocate,engine,FreeBytes);
 }
 internal static VisitCaptureForm ComposeChecked(IWavePort port,Func<bool> permit,Func<string> allocate,Func<CancellationToken,IVisitRecognizer> engine,Func<string,long> available){
  VisitStore.Probe();
  if(port==null||!port.Available||!(port is IWaveIdentity))
   return new VisitCaptureForm("V712　入力機器の識別が未対応です。録音は開始できません。");
  if(permit==null||allocate==null||engine==null||!permit())
   return new VisitCaptureForm("V713　保存先または利用条件を確認できません。録音は開始できません。");
  return new VisitCaptureForm(new VisitInputSelection(port,permit),input=>{
   if(!permit())throw new InvalidOperationException("HOLD");
   string folder;
   try{folder=allocate();}
   catch(IOException){throw new StorageHold();}
   catch(UnauthorizedAccessException){throw new StorageHold();}
   catch(System.Security.SecurityException){throw new StorageHold();}
   Action checkSpace=()=>{
   long free;
   try{free=available(folder);}catch{free=-1;}
   if(free<0)throw new StorageHold("V718　保存先の空き容量を確認できません。録音は開始していません。");
   if(free<RequiredMiB*1048576L)throw new StorageHold("V718　保存先の空きが不足しています。録音は開始していません。"+
    Environment.NewLine+"空き "+(free/1048576L)+" MiB ／ 必要 "+RequiredMiB+" MiB。管理担当にご相談ください。");
   };
   checkSpace();
   var flow=new VisitFlow(folder,input,token=>{
    if(!permit())throw new RecognitionHeld();
    return engine(token);
   });
   flow.BeforeCapture=checkSpace;
   var wave=input as WaveCapture;
   if(wave!=null)wave.CheckBeforeStart=checkSpace;
   flow.CheckFreeBytes=()=>available(folder);
   return flow;
  });
 }
 // Checks local files only. Never initializes a capture device or launches the recognizer.
 public static int CheckEngine(string location){
  try{
   using(new LocalWhisper(location,()=>false,CancellationToken.None)){}
   return 0;
  }catch(DirectoryNotFoundException){return 715;}
   catch(FileNotFoundException){return 715;}
   catch(IOException e){return e.Message=="LAYOUT"?715:716;}
   catch{return 716;}
 }
 internal static string StartupIssues(bool identity,bool approved,bool capacity,int engine){
  return StartupReport(identity,approved,capacity,engine,true,RequiredMiB*1048576L);
 }
 static long AvailableStorage(){
  try{return FreeBytes(LocalRoot());}catch{return -1;}
 }
 internal static string StartupReport(bool identity,bool approved,bool capacity,int engine,bool protection,long available){
  return ReportMeasured(identity,approved,capacity?null:"V717　使用できるメモリの余裕を確認できません。",engine,protection,available);
 }
 internal static string ReportMeasured(bool identity,bool approved,string memoryIssue,int engine,bool protection,long available){
  var issues=new System.Collections.Generic.List<string>();
  if(!protection)issues.Add("V710　保護保存の事前確認ができません。");
  if(!identity)issues.Add("V712　この版は録音機器の識別に対応していません。");
  if(!approved)issues.Add("V713　本番利用が有効になっていません。");
  if(engine==715)issues.Add("V715　文字起こし部品の不足または配置違いがあります。");
  else if(engine!=0)issues.Add("V716　文字起こし部品の内容または保存場所を照合できません。");
  if(memoryIssue!=null)issues.Add(memoryIssue);
  if(available<0)issues.Add("V718　保存先の場所または空き容量を確認できません。");
  else if(available<RequiredMiB*1048576L)issues.Add("V718　保存先の空き "+(available/1048576L)+" MiB ／ 必要 "+RequiredMiB+" MiB。");
  if(issues.Count==0)return null;
  bool retry=identity&&approved&&protection&&engine==0;
  return String.Join(Environment.NewLine,issues)+Environment.NewLine+
   (retry?"録音は開始していません。条件が整ったら「開始条件を再確認」（Alt+T）を押してください。自動で録音は始まりません。":"録音は開始していません。管理担当に上記の番号をお知らせください。");
 }
 public static VisitCaptureForm CreateMain(){
  try{
   bool protection=true;
   try{VisitStore.Probe();}catch{protection=false;}
   var port=new WindowsWavePort();
   string memoryIssue=VisitCapacity.StartupIssue();
   string issues=ReportMeasured(port.Available,OperationsReady(),memoryIssue,CheckEngine(AppDomain.CurrentDomain.BaseDirectory),protection,AvailableStorage());

   var main=issues!=null?new VisitCaptureForm(issues):Compose(port,()=>OperationsReady()&&VisitCapacity.PermitInput(),Allocate,
    token=>new LocalWhisper(AppDomain.CurrentDomain.BaseDirectory,()=>OperationsReady()&&VisitCapacity.BeforeLiveEngine(token),token));
   if(protection&&OperationsReady()){
    var saved=new Button{Text="下書き・保存済み字幕を開く(&D)",AutoSize=true};
    main.Controls[0].Controls.Add(saved);
    saved.Click+=(s,e)=>{
     if(!main.CanOpenHistory||!OperationsReady())return;
     string root;
     try{root=LocalRoot();}
     catch{MessageBox.Show(main,"保護保存先を確認できません。管理担当にご相談ください。","保存した下書き");return;}
     using(var screen=new SavedDraftForm(root))screen.ShowDialog(main);
    };
    var button=new Button{Text="中断の確認・文字起こしの再開(&P)",AutoSize=true};
    main.Controls[0].Controls.Add(button);
    main.BindHistory(saved,button);
    button.Click+=(s,e)=>{
     if(!OperationsReady()||(!main.CanOpenHistory&&main.InspectOnly==null))return;
     string root;
     try{root=LocalRoot();}
     catch{MessageBox.Show(main,"保護保存先を確認できません。管理担当にご相談ください。","中断の確認");return;}
     using(var screen=OpenResume(main,root))if(screen!=null)screen.ShowDialog(main);
    };
   }
   return main;
  }catch(RecognitionHeld reason){return new VisitCaptureForm((reason.InputIssue??"V717　メモリを確認できません。")+" 録音は開始していません。条件が整ったら再確認してください。");}
  catch{return new VisitCaptureForm("V710　保護保存の事前確認ができません。録音は開始できません。");}
 }
 internal static ResumeVisitForm OpenResume(VisitCaptureForm main,string root){
  string only=main.InspectOnly;
  if(only==null&&!main.CanOpenHistory)return null;
  var screen=new ResumeVisitForm(root,token=>new LocalWhisper(AppDomain.CurrentDomain.BaseDirectory,()=>OperationsReady()&&VisitCapacity.BeforeLiveEngine(token),token),new VisitPlayback(),only,main.TranscriptProof,main.InterruptedProof);
  if(only!=null)screen.FormClosed+=(s,e)=>main.AfterInspection(screen.VerifiedInterruption);
  return screen;
 }
 // Report all independent blockers. No audio device enumeration, history scan or folder creation.
 internal static int CheckAll(){
  int mask=0;
  try{VisitStore.Probe();}catch{mask|=1;}
  if(!WindowsWaveQuery.Supported)mask|=2;
  if(!OperationsReady())mask|=4;
  int engine=CheckEngine(AppDomain.CurrentDomain.BaseDirectory);
  if(engine!=0)mask|=engine==715?8:16;
  if(!ResourceGate())mask|=32;
  if(AvailableStorage()<RequiredMiB*1048576L)mask|=64;
  return 1024+mask;
 }
 [STAThread]
 public static int Main(string[] args){
  if(args.Length==1&&args[0]=="--check-all")return CheckAll();
  if(args.Length==1&&args[0]=="--check-engine")return CheckEngine(AppDomain.CurrentDomain.BaseDirectory);
  if(args.Length>1||args.Length==1&&args[0]!="--check"&&args[0]!="--record")return 64;
  Application.EnableVisualStyles();
  Application.SetCompatibleTextRenderingDefault(false);
  if(args.Length==1&&args[0]=="--check"){
   using(var main=CreateMain())return main.StartupCode;
  }
  return RunInteractive(CreateMain,form=>Application.Run(form));
 }
 internal static int RunInteractive(Func<VisitCaptureForm> create,Action<VisitCaptureForm> run){
  while(true){
   using(var main=create()){
    run(main);
    if(!main.RetryStartup)return main.StartupCode;
   }
  }
 }
}













