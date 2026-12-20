using System;
using System.IO;
using System.Drawing;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;

public sealed class ResumeVisitForm:Form {
 readonly ComboBox list=new ComboBox{DropDownStyle=ComboBoxStyle.DropDownList,Width=440,AccessibleName="再開候補（保存先の作成日時が新しい順）"};
 readonly Label info=new Label{AutoSize=true};
 readonly Button verify=new Button{Text="保存状態を確認(&V)",AutoSize=true,Enabled=false};
 readonly Button run=new Button{Text="残りを文字起こし(&R)",AutoSize=true,Enabled=false};
 readonly string root;
 readonly Func<CancellationToken,IVisitRecognizer> engine;
 bool working,closeAfterRead;
 internal string VerifiedInterruption{get;private set;}
 public VisitReviewForm Review{get;private set;}
 string selected,resumeIdentity;
 int total,position;
 readonly IVisitPlayback output;
 readonly ComboBox ranges=new ComboBox{Width=340,DropDownStyle=ComboBoxStyle.DropDownList,Visible=false,AccessibleName="保護音声の再生範囲"};
 readonly Button play=new Button{AutoSize=true,Visible=false,Enabled=false,Text="選択範囲を聞く(&P)"};
 readonly System.Windows.Forms.Timer clock=new System.Windows.Forms.Timer();
 byte[] audio;
 bool playbackFault;
 int epoch,verifiedLength;
 Tuple<int,int,string> audioSnapshot;
 CancellationTokenSource listening;
 const int SpanBytes=30*32000;
 void Silence(){
  epoch++;clock.Stop();
  if(listening!=null)listening.Cancel();
  if(audio==null)return;
  try{output.Stop();}
  catch{
   playbackFault=true;VerifiedInterruption=null;selected=null;
   play.Enabled=ranges.Enabled=list.Enabled=verify.Enabled=run.Enabled=false;
   info.Text="再生停止を確認できません。周囲への音漏れに注意し、画面を閉じてください。";
  }
  finally{Array.Clear(audio,0,audio.Length);audio=null;play.Text=playbackFault?"再生停止未確認":"選択範囲を聞く(&P)";}
 }
 protected override void Dispose(bool disposing){
  if(disposing){Silence();clock.Dispose();}
  base.Dispose(disposing);
 }
 void ResetRanges(){
  resumeIdentity=null;VerifiedInterruption=null;Silence();audioSnapshot=null;verifiedLength=0;ranges.Items.Clear();play.Enabled=false;ranges.Visible=play.Visible=false;
 }
 static string Stamp(int bytes){return TimeSpan.FromTicks((long)bytes*TimeSpan.TicksPerSecond/32000).ToString(@"hh\:mm\:ss\.fff");}
 void Offer(int bytes,bool requireChoice=false){
  verifiedLength=bytes;
  for(int i=0;i<bytes;i+=SpanBytes)ranges.Items.Add(Stamp(i)+" ～ "+Stamp(Math.Min(bytes,i+SpanBytes)));
  ranges.SelectedIndex=requireChoice?-1:ranges.Items.Count-1;
  play.Enabled=!playbackFault&&ranges.SelectedIndex>=0;ranges.Visible=play.Visible=true;
 }
 static byte[] ReadRange(Choice choice,int start,int expected,CancellationToken cancel,Tuple<int,int,string> snapshot){
  cancel.ThrowIfCancellationRequested();
  int size=Math.Min(SpanBytes,expected-start);
  if(size<=0||start<0)throw new InvalidDataException();
  var data=new byte[44+size];
  try{
   using(var w=new BinaryWriter(new MemoryStream(data))){
    w.Write(0x46464952);w.Write(size+36);w.Write(0x45564157);w.Write(0x20746d66);
    w.Write(16);w.Write((short)1);w.Write((short)1);w.Write(16000);w.Write(32000);
    w.Write((short)2);w.Write((short)16);w.Write(0x61746164);w.Write(size);
    Action<int,byte[]> copy=(pos,b)=>{
     int a=Math.Max(pos,start),end=Math.Min(pos+b.Length,start+size);
     if(end<=a)return;
     if(w.BaseStream.Position!=44+a-start)throw new InvalidDataException();
     w.Write(b,a-pos,end-a);
    };
    int actual;
    if(choice.Incomplete){
     using(VisitFlow.EnterJob()){
      var check=VisitSession.InspectStoppedSnapshot(choice.Path,copy,cancel);
      
      if(!check.Equals(snapshot))throw new InvalidDataException("CHANGED");
      actual=check.Item1;
     }
    }else if(choice.Unclosed){
     var current=VisitSession.InspectUnclosed(choice.Path,copy,cancel);
     if(!current.Equals(snapshot))throw new InvalidDataException("CHANGED");
     actual=current.Item1;
    }else{
     var current=VisitSession.InspectInterruptedSnapshot(choice.Path,copy,cancel);
     if(!current.Equals(snapshot))throw new InvalidDataException("CHANGED");
     actual=current.Item1;
    }
    if(actual!=expected||w.BaseStream.Position!=data.Length)throw new InvalidDataException();
   }
   return data;
  }catch{Array.Clear(data,0,data.Length);throw;}
 }
 async Task Listen(){
  if(playbackFault)return;
  if(audio!=null||working){Silence();return;}
  var choice=list.SelectedItem as Choice;
  if(choice==null||(!choice.Interrupted&&!choice.Unclosed&&!choice.Incomplete)||ranges.SelectedIndex<0)return;
  int token=++epoch,start=ranges.SelectedIndex*SpanBytes,length=verifiedLength;
  string verifiedInfo=info.Text;
  listening=new CancellationTokenSource();
  var cancel=listening.Token;
  Busy(true);ranges.Enabled=false;play.Text="再生を取り消す(&P)";
  try{
   var snapshot=audioSnapshot;
   var bytes=await Task.Run(()=>ReadRange(choice,start,length,cancel,snapshot),cancel);
   if(token!=epoch||IsDisposed||choice!=list.SelectedItem){Array.Clear(bytes,0,bytes.Length);return;}
   audio=bytes;output.Play(audio);play.Text="再生停止(&P)";
   clock.Interval=(bytes.Length-44+31)/32+200;clock.Start();
  }catch(OperationCanceledException){
   if(!IsDisposed&&!playbackFault&&choice==list.SelectedItem)info.Text=verifiedInfo;
  }catch{ResetRanges();if(!playbackFault)info.Text="音声を照合または再生できません。保存状態を確認し直してください。";}
  finally{
   listening.Dispose();listening=null;
   if(!IsDisposed&&!Disposing){
    Busy(false);
    if(closeAfterRead&&!playbackFault)Close();
    else if(!playbackFault){
     ranges.Enabled=true;
     if(audio==null)play.Text="選択範囲を聞く(&P)";
    }
   }
  }
 }
 Func<string,long> measureSpace=VisitApplication.FreeBytes;
 public ResumeVisitForm(string location,Func<CancellationToken,IVisitRecognizer> factory):this(location,factory,new VisitPlayback()){}
 public ResumeVisitForm(string location,Func<CancellationToken,IVisitRecognizer> factory,IVisitPlayback player):this(location,factory,player,null){}
 readonly string expectedProof;
 internal ResumeVisitForm(string location,Func<CancellationToken,IVisitRecognizer> factory,IVisitPlayback player,string only):this(location,factory,player,only,null){}
 readonly string interruptedProof;
 internal ResumeVisitForm(string location,Func<CancellationToken,IVisitRecognizer> factory,IVisitPlayback player,string only,string proof):this(location,factory,player,only,proof,null){}
 internal ResumeVisitForm(string location,Func<CancellationToken,IVisitRecognizer> factory,IVisitPlayback player,string only,string proof,string interrupted){
  interruptedProof=interrupted;
  expectedProof=proof;
  output=player;
  clock.Tick+=(s,e)=>Silence();
  Deactivate+=(s,e)=>Silence();
  ranges.SelectedIndexChanged+=(s,e)=>{Silence();play.Enabled=!playbackFault&&ranges.SelectedIndex>=0;};
  play.Click+=async(s,e)=>await Listen();
  root=Path.GetFullPath(location);engine=factory;
  Text="訪問記録　｜　中断の確認・文字起こしの再開";
  ClientSize=new Size(680,340);Font=new Font("Yu Gothic UI",11);
  var bar=new FlowLayoutPanel{Dock=DockStyle.Fill,Padding=new Padding(15),AutoScroll=true,WrapContents=false,FlowDirection=FlowDirection.TopDown};
  Action fit=()=>{
   int width=Math.Max(100,ClientSize.Width-bar.Padding.Horizontal-info.Margin.Horizontal-SystemInformation.VerticalScrollBarWidth);
   info.MaximumSize=new Size(width,0);list.Width=width;
  };
  ClientSizeChanged+=(s,e)=>fit();fit();
  Controls.Add(bar);bar.Controls.Add(list);bar.Controls.Add(verify);bar.Controls.Add(info);bar.Controls.Add(run);bar.Controls.Add(ranges);bar.Controls.Add(play);
  info.Text="保存先の作成日時が新しい順です。録音を選んでください。マイクは使用しません。";
  list.SelectedIndexChanged+=(s,e)=>{ResetRanges();selected=null;run.Enabled=false;if(playbackFault)return;verify.Enabled=!working&&list.SelectedIndex>=0;info.Text="保存状態を確認してください。";};
  verify.Click+=async(s,e)=>await Verify();
  run.Click+=async(s,e)=>await ResumeSelected();
  FormClosing+=(s,e)=>{
   if(working){
    e.Cancel=true;
    if(listening!=null&&e.CloseReason==CloseReason.UserClosing){
     closeAfterRead=true;
     Silence();
     play.Enabled=false;
     info.Text="再生を取り消しています。音声の照合が終了したら閉じます。";
    }
    return;
   }
   bool priorFault=playbackFault;
   Silence();
   if(!priorFault&&playbackFault&&e.CloseReason==CloseReason.UserClosing)e.Cancel=true;
  };
  try{
   var candidates=new System.Collections.Generic.List<Choice>();
   foreach(string dir in Directory.EnumerateDirectories(root)){
    if(only!=null&&!string.Equals(dir,only,StringComparison.OrdinalIgnoreCase))continue;
    string key=Path.GetFileName(dir);
    if(!Regex.IsMatch(key,@"\A[a-f0-9]{32}\z")||(File.GetAttributes(dir)&FileAttributes.ReparsePoint)!=0)continue;
    if(only!=null&&expectedProof!=null){
     if(VisitSession.MissingStages(dir))candidates.Add(new Choice{Path=dir,Incomplete=true,Label="字幕未完了・要照合 "});
     continue;
    }
    if(File.Exists(Path.Combine(dir,"interrupted.dpapi"))){
     candidates.Add(new Choice{Path=dir,Interrupted=true,Label="中断・確認・再生のみ "});
     continue;
    }
    if(VisitSession.UnclosedCandidate(dir)){
     candidates.Add(new Choice{Path=dir,Unclosed=true,Label="終了記録なし・確認・再生のみ "});
     continue;
    }
    if(only!=null)continue;
    if(VisitSession.MissingStages(dir)&&(Directory.GetFiles(dir,"hold-*.dpapi").Length==Directory.GetFiles(dir,"claim-*.dpapi").Length||
       Directory.GetFiles(dir,"claim-*.dpapi.*.partial").Length>0)){
     candidates.Add(new Choice{Path=dir,Incomplete=true,Label="字幕未完了・要照合 "});
     continue;
    }
    if(!File.Exists(Path.Combine(dir,"hold-000000.dpapi")))continue;
    int holds=Directory.GetFiles(dir,"hold-*.dpapi").Length;
    if(holds!=Directory.GetFiles(dir,"claim-*.dpapi").Length+1)continue;
    candidates.Add(new Choice{Path=dir,Label="文字起こし再開候補・要照合"});
   }
   foreach(var item in candidates)item.Created=Directory.GetCreationTimeUtc(item.Path);
   candidates.Sort((a,b)=>{
    int byTime=b.Created.CompareTo(a.Created);
    return byTime!=0?byTime:StringComparer.Ordinal.Compare(a.Path,b.Path);
   });
   int widest=0;
   foreach(var item in candidates){
    item.Label=item.Created.ToLocalTime().ToString("yyyy/MM/dd HH:mm:ss")+"  "+Path.GetFileName(item.Path).Substring(0,8)+"  "+item.Label.Trim();
    widest=Math.Max(widest,TextRenderer.MeasureText(item.Label,list.Font).Width);
    list.Items.Add(item);
   }
   list.DropDownWidth=Math.Max(list.Width,widest+SystemInformation.VerticalScrollBarWidth+12);
   if(list.Items.Count==0)info.Text=only==null?"再開候補はありません。":"今回の保護記録を確認できません。管理担当にご相談ください。";
   else if(only!=null)list.SelectedIndex=0;
  }catch{list.Items.Clear();info.Text="保存先を確認できません。";}
 }
 sealed class Choice {public DateTime Created;public bool Interrupted,Unclosed,Incomplete;public string Path,Label;public override string ToString(){return Label;}}
 void Busy(bool b){working=b;if(playbackFault)return;list.Enabled=!b;verify.Enabled=!b&&list.SelectedIndex>=0;run.Enabled=false;}
 async Task Verify(){
  var choice=list.SelectedItem as Choice;if(working||choice==null)return;
  VerifiedInterruption=null;
  ResetRanges();if(playbackFault)return;Busy(true);selected=null;info.Text="録音と字幕の照合中です。";
  try{
   if(choice.Incomplete){
    var partial=await Task.Run(()=>{using(VisitFlow.EnterJob())return expectedProof==null?VisitSession.InspectStoppedSnapshot(choice.Path):VisitSession.InspectCurrentStopped(choice.Path,expectedProof);});
    
    audioSnapshot=partial;
    if(expectedProof!=null)VerifiedInterruption=choice.Path;
    Offer(partial.Item1);
    ranges.SelectedIndex=Math.Min(ranges.Items.Count-1,partial.Item2/SpanBytes);
    info.Text="保護音声 "+Stamp(partial.Item1)+" ／ 字幕保存済み "+Stamp(partial.Item2)+
      Environment.NewLine+"処理結果が不明です。音声の確認のみ可能です。管理担当にご相談ください。";
    return;
   }
   if(choice.Unclosed){
    info.Text="終了記録がないため、残っている保護音声だけを照合しています。";
    var inspected=await Task.Run(()=>VisitSession.InspectUnclosed(choice.Path));
    if(interruptedProof!=null&&inspected.Item3!=interruptedProof)throw new InvalidDataException("CHANGED");
    audioSnapshot=inspected;
    Offer(audioSnapshot.Item1);
    info.Text="保護音声は "+Stamp(audioSnapshot.Item1)+" まで。"+Environment.NewLine+
     (audioSnapshot.Item2==0?"字幕との照合なし。":"字幕と照合済み "+Stamp(audioSnapshot.Item2)+" まで。"+(audioSnapshot.Item2<audioSnapshot.Item1?" 以降は字幕との照合なし。":""))+
     Environment.NewLine+"終了記録がなく末尾の欠落は不明です。再生のみ可能です。";
    return;
   }
   if(choice.Interrupted){
    info.Text="中断前に保護した音声を照合しています。";
    var inspected=await Task.Run(()=>VisitSession.InspectInterruptedSnapshot(choice.Path));
    if(interruptedProof!=null&&inspected.Item3!=interruptedProof)throw new InvalidDataException("CHANGED");
    audioSnapshot=inspected;
    int bytes=audioSnapshot.Item1;
    Offer(bytes,inspected.Item3.StartsWith("STOP|",StringComparison.Ordinal));
    VerifiedInterruption=choice.Path;
    string warning=inspected.Item3.StartsWith("STOP|",StringComparison.Ordinal)?"停止操作後の音声が含まれる可能性があります。必要な範囲を選んでください。\r\n":
     inspected.Item3.StartsWith("INPUT|",StringComparison.Ordinal)?"入力が停滞しました。音声の連続性は未確認です。\r\n":"";
    info.Text=warning+"中断前の保護音声を先頭から "+TimeSpan.FromTicks(bytes*TimeSpan.TicksPerSecond/32000).ToString(@"hh\:mm\:ss\.fff")+" まで確認しました。\r\n以降は未確認です。文字起こしの再開や下書き作成はできません。";
    return;
   }
   var session=await Task.Run(()=>VisitSession.ReopenStopped(choice.Path));
   if(!session.HasPendingRecognition)throw new InvalidDataException();
   resumeIdentity=session.ResumeIdentity;selected=choice.Path;total=session.TotalBytes;position=session.RecognizedBytes;
   info.Text=String.Format("録音 {0:0.000} 秒、残り {1:0.000} 秒。日時を確認して再開してください。",total/32000.0,(total-position)/32000.0);
  }catch(VisitFlow.OtherJob conflict){info.Text=conflict.Message;}
  catch{info.Text="再開位置を照合できません。記録を残して管理担当にご相談ください。";}
  finally{Busy(false);run.Enabled=selected!=null;}
 }
 async Task ResumeSelected(){
  var choice=list.SelectedItem as Choice;if(playbackFault||working||choice==null||choice.Path!=selected||resumeIdentity==null)return;
  var progress=new VisitFlow.ResumeProgress{Space=measureSpace};
  Busy(true);selected=null;info.Text="保存状態と再開条件を照合中です。";
  try{

   VisitDraft draft;
   using(var monitor=new System.Windows.Forms.Timer{Interval=250}){
    int displayed=-1;
    monitor.Tick+=(s,e)=>{
     int done=progress.SavedBytes;
     if(done<position||done>total||done<=displayed||IsDisposed||Disposing||!monitor.Enabled)return;
     displayed=done;
     info.Text="保護音声 "+Stamp(total)+" ／ 字幕保存済み "+Stamp(done)+Environment.NewLine+
      (done==total?"全区間の保存を終え、下書きを照合中です。":"文字起こし中です。未処理の音声長 "+Stamp(total-done)+"（処理中を含む）");
    };
    monitor.Start();
    try{draft=await VisitFlow.ResumeTracked(choice.Path,total,position,engine,progress,resumeIdentity);}
    finally{monitor.Stop();}
   }
   info.Text=draft.MissingTail?"末尾の字幕がありません。音声を確認してください。":"文字起こしが終わりました。下書きをご確認ください。";
   Review=new VisitReviewForm(draft);
   if(Visible){using(Review)Review.ShowDialog(this);}
   list.Items.Remove(choice);
   info.Text=draft.MissingTail?"末尾に字幕がありません。音声の確認が必要です。":"文字起こしを完了しました。";
  }catch(VisitFlow.OtherJob conflict){info.Text=conflict.Message+" 保存状態を再確認してください。";}
  catch(VisitFlow.ResumeStorageHold reason){
   info.Text=reason.Message+"音声と字幕は保存済みの範囲まで残っています。再録音は不要です。"+
    Environment.NewLine+"空きを確認後、「保存状態を確認」（Alt+V）→「残りを文字起こし」（Alt+R）で再開してください。";
  }
  catch(RecognitionHeld reason){
   info.Text=(reason.LowCapacity?"メモリ不足です。他の処理が終わるまでお待ちください。"+reason.CapacityDetail:"文字起こしの開始条件を確認できません。繰り返す場合は管理担当にご相談ください。")+
    Environment.NewLine+"再録音は不要です。「保存状態を確認」（Alt+V）の後、「残りを文字起こし」（Alt+R）で再開できます。";
  }
  catch(VisitSession.ResumeMismatch mismatch){info.Text=mismatch.Message;}
  catch{
   // Only after the claim has committed. Verification still checks the full protected snapshot.
   if(progress.SavedBytes>=0&&progress.SavedBytes<total&&list.SelectedItem==choice){
    int index=list.SelectedIndex;
    choice.Incomplete=true;
    choice.Label=choice.Label.Replace("文字起こし再開候補・要照合","字幕未完了・要照合");
    list.Items[index]=choice;
    list.SelectedIndex=index;
    resumeIdentity=null;
    info.Text="文字起こしの完了を確認できません。再実行はできません。"+
     Environment.NewLine+"「保存状態を確認」（Alt+V）で音声と字幕の保存範囲を照合してください。";
   }else info.Text="再開または照合ができません。録音を残して管理担当にご相談ください。";
  }
  finally{Busy(false);}
 }
}









