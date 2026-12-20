using System;
using System.Drawing;
using System.Windows.Forms;
using System.Threading.Tasks;

// The host supplies an authorized, explicitly selected input. No default microphone.
public sealed class VisitCaptureForm:Form {
 bool discovering,discardList;
 VisitFlow flow;
 VisitInputSelection selection;
 Func<IVisitInput,VisitFlow> make;
 readonly Button nextVisit=new Button{Text="次の面談を準備(&N)",AutoSize=true,Enabled=false,Visible=false};
 readonly Button discover=new Button{Text="入力機器を確認(&L)",AutoSize=true,Enabled=false};
 readonly ComboBox devices=new ComboBox{DropDownStyle=ComboBoxStyle.DropDownList,Width=470,Enabled=false};
 public VisitCaptureForm(VisitInputSelection selector,Func<IVisitInput,VisitFlow> factory):this((VisitFlow)null){
  if(selector==null||factory==null)throw new ArgumentNullException();
  selection=selector;make=factory;consent.Enabled=true;
  consent.Text="面談の録音について同意を確認しました";
  state.Text="同意を確認し、入力機器を選んでください。";
  var bar=(FlowLayoutPanel)Controls[0];
  bar.Controls.Add(nextVisit);
  nextVisit.Click+=(s,e)=>{
   if(!nextVisit.Enabled||job==null)return;
   if(job.IsFaulted){
    if(checkedInterruption==null||checkedInterruption!=InspectOnly)return;
   }else if(job.Status!=TaskStatus.RanToCompletion||Review==null||!Review.IsDisposed||Review.Saving)return;
   checkedInterruption=null;
   nextVisit.Enabled=false;nextVisit.Visible=false;
   timer.Stop();selection.DeviceChanged();DetachWatch();
   devices.Items.Clear();devices.Enabled=false;
   consent.Checked=false;discover.Enabled=false;start.Enabled=false;stop.Enabled=false;
   resume.Visible=false;resume.Enabled=false;
   changedDuringInput=false;Review=null;flow=null;job=null;
   state.Text="次の面談です。今回の録音同意を確認して、機器を選んでください。";
   consent.Enabled=true;UpdateHistory();consent.Focus();
  };
  bar.Controls.Add(discover);bar.Controls.Add(devices);
  bar.Controls.SetChildIndex(discover,1);bar.Controls.SetChildIndex(devices,2);
  consent.TabIndex=0;discover.TabIndex=1;devices.TabIndex=2;start.TabIndex=3;
  stop.TabIndex=4;state.TabIndex=5;resume.TabIndex=6;nextVisit.TabIndex=7;
  devices.AccessibleName="録音に使用する入力機器";
  Action fit=()=>state.MaximumSize=new Size(Math.Max(120,bar.ClientSize.Width-bar.Padding.Horizontal-state.Margin.Horizontal-SystemInformation.VerticalScrollBarWidth),0);
  bar.ClientSizeChanged+=(s,e)=>fit();
  ClientSize=new Size(640,335);fit();
  consent.CheckedChanged+=(s,e)=>{
   if(!consent.Enabled)return;
   if(discovering){
    discardList=true;
    state.Text=consent.Checked?"前の機器確認の終了後、もう一度「入力機器を確認」を押してください。":"同意が取り消されたため、機器一覧を破棄しました。録音は開始していません。";
   }
   if(!consent.Checked)DetachWatch();
   selection.Clear();devices.Items.Clear();devices.Enabled=false;start.Enabled=false;discover.Enabled=consent.Checked&&!discovering;
  };
  Timer listReminder=null;
  Disposed+=(s,e)=>{if(listReminder!=null)listReminder.Stop();if(discovering){discardList=true;selection.Clear();}};
  discover.Click+=async(s,e)=>{
   if(discovering||job!=null||!consent.Checked)return;
   discovering=true;discardList=false;
   devices.Items.Clear();devices.Enabled=false;start.Enabled=false;discover.Enabled=false;
   state.Text="入力機器を確認中です。同意を外すと取り消せます。録音は開始していません。";
   try{
    var watch=selection.Watch;
    if(watch!=null&&(!watch.Attach(Handle)||!watch.Watching)){
     devices.Enabled=false;state.Text="機器の切断を監視できません。録音は開始していません。";return;
    }
    if(discardList||!consent.Checked)return;
    var query=selection.PrepareList();
    string[] labels;
    using(var reminder=new Timer{Interval=5000}){
     reminder.Tick+=(sender,args)=>{
      reminder.Stop();
      if(IsDisposed||Disposing||!discovering||discardList||!consent.Checked)return;
      state.Text="機器の応答が遅れています。録音は開始していません。待つか、同意を外して取り消してください。応答が戻るまで再確認はできません。";
     };
     listReminder=reminder;
     reminder.Start();
     labels=await Task.Run(query);
    }
    if(discardList||IsDisposed||Disposing||!consent.Checked||job!=null)return;
    devices.Items.AddRange(labels);devices.SelectedIndex=-1;devices.Enabled=devices.Items.Count>0;
    state.Text=devices.Enabled?"使用する機器を選択してください。":"入力機器が見つかりません。";
   }catch(RecognitionHeld reason){if(!discardList&&!IsDisposed&&!Disposing)ResetBeforeInput(reason);}
   catch{if(discardList||IsDisposed||Disposing)return;devices.Enabled=false;state.Text=consent.Checked?"機器または保護保存を確認できません。録音は開始していません。":"同意が取り消されたため、機器一覧を破棄しました。録音は開始していません。";}
   finally{
    listReminder=null;
    discovering=false;UpdateHistory();
    if(!IsDisposed&&!Disposing){
     discover.Enabled=job==null&&consent.Checked;
     if(discardList&&discover.Enabled)state.Text="前の一覧は破棄しました。「入力機器を確認」を押してください。";
    }
   }
  };
  devices.SelectedIndexChanged+=(s,e)=>{
   start.Enabled=false;
   if(job!=null||!consent.Checked||devices.SelectedIndex<0)return;
   start.Enabled=selection.Identifiable(devices.SelectedIndex);
   state.Text=start.Enabled?"選択した機器で録音を開始できます。":"同名の機器があるか、機器を識別できません。別の機器を選ぶか、入力機器を再確認してください。";
  };
 }
 readonly CheckBox consent=new CheckBox{Text="録音の同意と選択した機器を確認しました",AutoSize=true};
 readonly Button start=new Button{Text="録音開始(&R)",AutoSize=true,Enabled=false};
 readonly Button stop=new Button{Text="停止して下書きを作成(&S)",AutoSize=true,Enabled=false};
 readonly Button resume=new Button{Text="残りの文字起こしを再開(&C)",AutoSize=true,Visible=false,Enabled=false};
 readonly Label state=new Label{AutoSize=true};
 readonly Timer timer=new Timer{Interval=200};
 Task<VisitDraft> job;
 public VisitReviewForm Review{get;private set;}
 Button savedHistory,resumeHistory;
 internal void BindHistory(Button saved,Button resumeButton){
  savedHistory=saved;resumeHistory=resumeButton;
  saved.TabIndex=8;resumeButton.TabIndex=9;
  consent.CheckedChanged+=(s,e)=>UpdateHistory();
  UpdateHistory();
 }
 void UpdateHistory(){
  if(savedHistory==null||IsDisposed||Disposing)return;
  savedHistory.Enabled=CanOpenHistory;
  resumeHistory.Enabled=CanOpenHistory||InspectOnly!=null;
 }
 public bool CanOpenHistory{get{return !discovering&&job==null&&!consent.Checked;}}
 string checkedInterruption;
 internal void AfterInspection(string verified){
  if(IsDisposed||Disposing||job==null||!job.IsFaulted)return;
  checkedInterruption=null;
  nextVisit.Enabled=false;nextVisit.Visible=false;
  if(verified==null||verified!=InspectOnly){RefreshProgress();return;}
  checkedInterruption=verified;
  state.Text=TranscriptProof!=null?"録音は照合済みです。字幕は未完了です。次の面談は別の記録になります。":"中断前の保存分を照合しました。末尾は未確認です。\r\n中断記録は残ります。次の面談は別の記録になります。";
  nextVisit.Visible=true;nextVisit.Enabled=true;
 }
 internal string InterruptedProof{get{return flow==null?null:flow.InterruptedProof;}}
 internal string TranscriptProof{get{return flow==null?null:flow.FailedTranscriptProof;}}
 internal string InspectOnly{
  get{
   if(selection==null||job==null||!job.IsFaulted||flow==null||Review!=null)return null;
   try{return selection.Released?flow.InterruptedFolder:null;}catch{return null;}
  }
 }
 public int StartupCode{get;private set;}
 internal bool RetryStartup{get;private set;}
 internal VisitCaptureForm(string reason):this((VisitFlow)null){
  StartupCode=int.Parse(reason.Substring(1,3),System.Globalization.CultureInfo.InvariantCulture);
  state.Text=reason;
  ClientSize=new Size(720,365);
  consent.Visible=start.Visible=stop.Visible=false;
  var bar=(FlowLayoutPanel)Controls[0];
  var numbers=new System.Collections.Generic.List<string>();
  foreach(string line in reason.Split(new[]{'\r','\n'},StringSplitOptions.RemoveEmptyEntries)){
   var code=System.Text.RegularExpressions.Regex.Match(line,@"\AV71[0235678](?=\s|$)");
   if(code.Success&&!numbers.Contains(code.Value))numbers.Add(code.Value);
  }
  string build=typeof(VisitCaptureForm).Module.ModuleVersionId.ToString("N").Substring(0,12).ToUpperInvariant();
  var summary=new Label{Name="startupSummary",AccessibleName="管理担当への連絡用番号",AutoSize=true,
   Text="本体 "+build+"　"+String.Join(" / ",numbers)};
  bar.Controls.Add(summary);bar.Controls.SetChildIndex(summary,0);
  Action fit=()=>{
   int width=Math.Max(120,bar.ClientSize.Width-bar.Padding.Horizontal-state.Margin.Horizontal-SystemInformation.VerticalScrollBarWidth);
   state.MaximumSize=summary.MaximumSize=new Size(width,0);
  };
  bar.ClientSizeChanged+=(s,e)=>fit();fit();
  state.AccessibleName="録音を開始できない理由";
  if(StartupCode==717||StartupCode==718){
   var retry=new Button{Name="retryStartup",Text="開始条件を再確認(&T)",AutoSize=true};
   Controls[0].Controls.Add(retry);
   retry.Click+=(sender,args)=>{
    if(RetryStartup||IsDisposed||Disposing||job!=null||consent.Checked||!Enabled)return;
    retry.Enabled=false;RetryStartup=true;Close();
   };
  }
 }
 public VisitCaptureForm(VisitFlow selected){
  flow=selected;Text="訪問記録　｜　録音";
  Font=new Font("Yu Gothic UI",11);ClientSize=new Size(640,245);
  var bar=new FlowLayoutPanel{Dock=DockStyle.Fill,AutoScroll=true,FlowDirection=FlowDirection.TopDown,WrapContents=false,Padding=new Padding(15)};
  Controls.Add(bar);bar.Controls.Add(consent);bar.Controls.Add(start);bar.Controls.Add(stop);bar.Controls.Add(state);bar.Controls.Add(resume);
  resume.Click+=(s,e)=>{
   if(flow==null||!flow.CanResume||job==null||!job.IsCompleted)return;
   resume.Enabled=false;resume.Visible=false;
   state.Text="保護した音声と字幕を照合中です。録音は再開しません。";
   job=flow.Resume();timer.Start();
  };
  state.Text=flow==null?"機器と保存先が未確認です。録音は開始できません。":"選択した機器と同意をご確認ください。";
  consent.Enabled=flow!=null;
  consent.CheckedChanged+=(s,e)=>start.Enabled=job==null&&flow!=null&&consent.Checked;
  start.Click+=(s,e)=>{
   if(job!=null||!consent.Checked)return;
   if(selection!=null){
    if(devices.SelectedIndex<0)return;
    try{flow=make(selection.Select(devices.SelectedIndex,true));if(flow==null)throw new InvalidOperationException();}
    catch(RecognitionHeld reason){ResetBeforeInput(reason);return;}
    catch(VisitApplication.StorageHold hold){consent.Checked=false;state.Text=hold.Message;return;}
    catch{consent.Checked=false;state.Text="機器が特定できないか、保存先を確認できません。選択し直してください。";return;}
   }
   if(flow==null)return;
   consent.Enabled=false;consent.Checked=false;start.Enabled=false;devices.Enabled=false;discover.Enabled=false;
   state.Text="保護保存と入力を確認中です。";
   job=flow.Start();stop.Text="停止（準備中は取消）(&S)";stop.Enabled=true;timer.Start();
  };
  stop.Click+=(s,e)=>{if(job!=null&&flow.CancelPreparation()){stop.Enabled=false;state.Text="開始取消中です。機器の解放を待っています。";}
   else if(job!=null&&flow.RequestStop()){stop.Enabled=false;state.Text=flow.StopPending?"録音停止は未確認です。会話を控えてお待ちください。":"停止処理中です。末尾を確認しています。";}};
  timer.Tick+=(s,e)=>RefreshProgress();
  FormClosing+=(s,e)=>{if(job!=null&&!job.IsCompleted){e.Cancel=true;state.Text="準備中・録音中は「停止」を押してください。処理が終わるまでお待ちください。";}};
  FormClosed+=(s,e)=>timer.Dispose();
 }
 static string Duration(int bytes){return TimeSpan.FromSeconds(bytes/32000.0).ToString(@"hh\:mm\:ss");}
 void ResetBeforeInput(RecognitionHeld reason){
  selection.DeviceChanged();DetachWatch();
  consent.Checked=false;consent.Enabled=true;devices.Items.Clear();devices.Enabled=false;
  start.Enabled=false;discover.Enabled=false;stop.Enabled=false;changedDuringInput=false;
  state.Text=(reason.InputIssue??"開始条件を確認できません。")+Environment.NewLine+
   "録音は開始していません。他の処理が終わったら同意を確認し、機器を選び直してください。";
 }
 void DetachWatch(){
  if(selection!=null&&selection.Watch!=null)selection.Watch.Detach();
 }
 protected override void OnHandleDestroyed(EventArgs e){
  try{
   if(selection!=null&&selection.Watch!=null){
    selection.DeviceChanged();
    if(job==null&&consent.Checked)consent.Checked=false;
    if(selection.Watch.Watching)DetachWatch();
   }
  }finally{base.OnHandleDestroyed(e);}
 }
 protected override void WndProc(ref Message message){
  // WM_DEVICECHANGE is global. Never infer which microphone changed from this alone.
  if(message.Msg==0x0219)DeviceNotice(message.WParam.ToInt64());
  base.WndProc(ref message);
 }
 void DeviceNotice(long kind){
  if(selection==null||kind!=7&&kind!=0x8000&&kind!=0x8003&&kind!=0x8004)return;
  selection.DeviceChanged();
  if(job==null){
   if(!consent.Checked)return;
   consent.Checked=false;
   state.Text="機器構成が変わりました。同意を確認して機器を選び直してください。";
  }else if(!flow.Ended){
   changedDuringInput=true;stop.Enabled=false;
   state.Text="機器構成が変わりました。受け取った音声を確認しています。";
  }
 }
 bool changedDuringInput;
 internal static string LimitMessage(int bytes,bool recording,bool limit,bool interrupted,bool verified){
  if(limit){
   if(interrupted)return "\r\n上限で停止中に中断しました。末尾の保護は未確認です。";
   if(!verified)return "\r\n90分の上限です。録音末尾の保護を確認中です。";
   return "\r\n90分で自動停止しました。以降の面談は別に記録してください。";
  }
  int remaining=VisitSession.StopBytes-bytes;
  if(!recording||interrupted||remaining>300*32000)return "";
  return "\r\n自動停止（90分）までの目安 "+Duration(Math.Max(0,remaining))+"。続きは別に記録してください。";
 }
 public void RefreshProgress(){
  try{RefreshProgressCore();}finally{UpdateHistory();}
 }
 void RefreshProgressCore(){
  if(job==null||Review!=null)return;
  if(flow.Active)stop.Text="停止して下書きを作成(&S)";
  stop.Enabled=!job.IsCompleted&&!flow.Ended&&!flow.Interrupted&&!flow.Stopping&&!changedDuringInput;
  int protectedBytes,ready,done;
  bool measured=flow.Progress(out protectedBytes,out ready,out done);
  string counts="保護済み "+Duration(protectedBytes)+"　文字起こし済み "+Duration(done);
  if(!measured)counts+="\r\n処理状況を再確認しています。";
  else if(!flow.Interrupted&&!changedDuringInput&&protectedBytes>done){
   counts+="\r\n未処理の音声長　認識待ち・処理中 "+Duration(ready-done);
   if(ready<protectedBytes)counts+="　区切り待ち "+Duration(protectedBytes-ready);
  }
  bool delayed=flow.InputDelayed;
  bool recording=!delayed&&flow.Active&&!flow.Stopping&&!flow.Interrupted&&!changedDuringInput;
  counts+=LimitMessage(protectedBytes,recording,flow.LimitStop,flow.Interrupted||changedDuringInput,flow.StopVerified);
  if(flow.MarkerRetained)counts+="\r\n録音管理情報が残っています。この記録は現行版で開いてください。";
  int storage=flow.StorageState;
  if(storage==VisitFlow.LessThanOneBlock&&recording){
   counts="空き不足。今すぐ別の方法でも記録してください。\r\n保存先の空きが音声5秒分未満です。保護済み時刻以降は未確認です。\r\n"+counts;
  }
  else if(storage==4)counts+="\r\nV719　中断情報を保存できません。保護済み時刻を控え、管理担当にご相談ください。";
  else if(storage==3)counts+="\r\nV719　録音の保護保存に失敗。上記の保護済み時刻以降は別に記録してください。";
  else if(recording&&storage==1)counts+="\r\n保存先の空きを確認できません。録音の保護済み時刻をご確認ください。";
  else if(recording&&storage==2)counts+="\r\n空き不足で上限まで録音できない可能性があります。別の記録方法をご準備ください。";
  if(!job.IsCompleted){
   string phase=flow.PreparationCancelled?"開始取消中・機器の解放待ち":changedDuringInput?"機器変更・停止確認中":flow.Interrupted?"入力中断・終了処理中":flow.Ended?"録音停止・照合中":flow.Stopping?"停止処理中":flow.Active?"録音中":"入力準備中";
   if(recording&&flow.DigitalSilence)phase="無音が5秒以上続いています。会話中ならマイクのミュートと接続を確認してください。録音は継続中です。";
   if(delayed&&!changedDuringInput&&!flow.Interrupted)phase="入力応答待ち・録音の継続を確認できません。別の方法でも記録してください。";
   if(delayed&&stop.Enabled)stop.Text="停止して保存分を確認(&S)";
   if(flow.StopPending&&!flow.Ended)phase="録音停止は未確認です。会話を控えてお待ちください。";
   string notice="";
   if(!flow.Interrupted&&!changedDuringInput&&storage!=3&&storage!=4){
    if(flow.WaitingForCapacity)notice=recording&&storage==0?"文字起こしはメモリの空きを待っています。録音の保護は継続します。":"文字起こしはメモリの空きを待っています。";
    else if(recording&&flow.HeldDuringCapture)
     notice=(flow.CapacityHold?"メモリ不足で自動再試行を終了。":"開始条件を満たさず文字起こしを保留。")+(storage==0?"録音は継続中です。":"")+"停止後に再開可否を確認します。"+flow.CapacityDetail;
    else if(flow.RecognitionFailed)notice=flow.FailureCode.Length==0?"文字起こしの保留状態を確認中です。":"文字起こしが停止しました。"+flow.FailureCode+" 録音の保護状況をご確認ください。";
   }
   state.Text=phase+"\r\n"+counts+(notice.Length==0?"":"\r\n"+notice);
   return;
  }
  timer.Stop();stop.Enabled=false;
  try{
   var draft=job.GetAwaiter().GetResult();
   Review=new VisitReviewForm(draft);
   state.Text=draft.MissingTail?(flow.LimitStop?"90分で自動停止。":"")+"末尾の字幕がありません。下書きで音声を確認してください。\r\n保護済み "+Duration(flow.ProtectedBytes):"下書きを確認してください。\r\n"+counts;
   if(selection!=null){
    var current=Review;
    current.Disposed+=(sender,args)=>{
     if(IsDisposed||Disposing||current!=Review||current.Saving||job==null||job.Status!=TaskStatus.RanToCompletion)return;
     DetachWatch();
     state.Text=current.HasChanges?"保存しなかった変更は引き継がれません。":current.SavedName==null?"字幕は保護済みです。下書きは保存していません。":current.SavedName.StartsWith("spare-")?"競合控えのみ保存。下書きには未反映です。":"下書きは保護保存済みです。";
     nextVisit.Visible=true;nextVisit.Enabled=true;
    };
   }
   if(Visible)Review.Show(this);
  }catch(VisitApplication.StorageHold hold){
   state.Text=hold.Message;
   if(selection!=null&&!flow.InputStarted&&flow.ProtectedBytes==0&&selection.Released){
    job=null;flow=null;selection.DeviceChanged();DetachWatch();
    devices.Items.Clear();devices.Enabled=false;discover.Enabled=false;
    consent.Enabled=true;consent.Checked=false;start.Enabled=false;changedDuringInput=false;
    state.Text+="\r\n保存先の確認後、同意を確認し、機器を選び直してください。";
   }
  }catch(VisitFlow.OtherJob conflict){
   state.Text=conflict.Message;
   if(flow.CanResume){
    resume.Visible=true;resume.Enabled=true;
    state.Text+="\r\n音声は保存済みです。残りの文字起こしを再開できます。";
   }else if(selection!=null){
    job=null;flow=null;selection.DeviceChanged();DetachWatch();
    devices.Items.Clear();devices.Enabled=false;discover.Enabled=false;
    consent.Enabled=true;consent.Checked=false;start.Enabled=false;changedDuringInput=false;
    state.Text+="\r\n録音は開始していません。同意を確認し、機器を選び直してください。";
   }  }catch(Exception failure){
   if(failure is WaveOpenFailure&&selection!=null&&!flow.InputStarted&&flow.ProtectedBytes==0){
    state.Text="録音機器を開けませんでした。録音は開始していません。";
    if(!selection.Released){
     state.Text+=" 機器の解放を確認できません。再開せず管理担当にご相談ください。";
     return;
    }
    job=null;flow=null;selection.DeviceChanged();DetachWatch();
    devices.Items.Clear();devices.Enabled=false;discover.Enabled=false;
    consent.Enabled=true;consent.Checked=false;start.Enabled=false;changedDuringInput=false;
    state.Text+=" 接続と使用状況を確認し、同意を確認して機器を選び直してください。";
    return;
   }
   var beforeInput=failure as RecognitionHeld;
   if(beforeInput!=null&&beforeInput.InputIssue!=null&&selection!=null&&selection.Released&&flow.ProtectedBytes==0&&!flow.CanResume){
    job=null;flow=null;ResetBeforeInput(beforeInput);return;
   }
   if(failure is VisitSession.ResumeMismatch){state.Text=failure.Message;return;}
   if(failure is OperationCanceledException&&flow.PreparationCancelled){
   state.Text=flow.StartedDuringCancellation?"開始を取り消しました。機器が一時的に動作した可能性があります。下書きは作成していません。":"開始を取り消しました。下書きは作成していません。";
   if(selection!=null&&selection.Released&&flow.ProtectedBytes==0){
    job=null;flow=null;selection.DeviceChanged();DetachWatch();
    devices.Items.Clear();devices.Enabled=false;discover.Enabled=false;
    consent.Enabled=true;consent.Checked=false;start.Enabled=false;changedDuringInput=false;
    state.Text+=" 同意を確認し、機器を選び直してください。";
   }else state.Text="取消を受け付けましたが、機器の解放を確認できません。録音停止は未確認です。会話を中断し、管理担当にご相談ください。";
   return;
   }
   if(flow.CanResume){
    resume.Visible=true;resume.Enabled=true;
    if(storage==VisitFlow.LessThanOneBlock&&!flow.ResumeSpaceHeld)
     counts+="\r\n録音時に保存先の空きが不足しました。再開前に空きをご確認ください。";
    string reason=flow.ResumeSpaceHeld?((failure is VisitFlow.ResumeStorageHold?failure.Message:"保存先の空きを確認できません。")+"空きを確認後、再開してください。"):flow.CapacityHold?"メモリ不足です。他の処理が終わってから再開してください。"+flow.CapacityDetail:
     flow.PrepareFailed?"文字起こしの準備に失敗しました。繰り返す場合は管理担当にご相談ください。":
     "文字起こしの開始条件を確認できません。条件が整ってから再開してください。";
    state.Text="録音は保護済みです。再録音は不要です。\r\n"+counts+"\r\n"+reason+"\r\n残りだけ再開できます（Alt+C）。";
    return;
   }
   if(selection!=null&&!selection.Released){
    state.Text="録音機器の解放を確認できません。録音停止は未確認です。会話を中断し、管理担当にご相談ください。下書きは開いていません。\r\n"+counts;
    return;
   }
   state.Text=(failure is VisitFlow.ResumePointFailure?failure.Message:flow.StopLate?"停止の応答が遅れました。停止操作後の音声が含まれる可能性があります。保存分を確認してください。":flow.InputDelayed?"音声入力が遅れ、連続性を確認できません。保存分を確認してください。":flow.InputFull?"録音が追いつかず、音声の連続性を確認できません。末尾を聞き直してください。":changedDuringInput?"機器構成が変わりました。":flow.Interrupted?"入力が中断しました。":flow.RecognitionFailed?"文字起こしが未完了です。"+flow.FailureCode:"開始または照合ができません。")+"下書きは開いていません。\r\n"+counts;
   if(!(failure is VisitFlow.ResumePointFailure)&&InspectOnly!=null)state.Text+="\r\n「中断の確認」（Alt+P）で今回の保存分を確認できます。";
  }
 }
}
























