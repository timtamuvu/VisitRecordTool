using System.Collections.Generic;
using System;
using System.Drawing;
using System.Windows.Forms;

public sealed class VisitReviewForm:Form {
 readonly Button reviewed=new Button{AutoSize=true,Text="確認済み・反映なし(&H)"};
 readonly Button revisions=new Button{AutoSize=true,Visible=false,Text="保存版と比較(&B)"};
 internal SavedDraftForm Comparison{get;private set;}
 readonly VisitDraft draft;
 readonly ComboBox target=new ComboBox{DropDownStyle=ComboBoxStyle.DropDownList,Width=240,AccessibleName="訂正文の反映先"};
 readonly Button homeWish=new Button{AutoSize=true,Visible=false,Enabled=false};
 readonly Button countMemo=new Button{AutoSize=true,Visible=false,Enabled=false};
 readonly Button applyNote=new Button{AutoSize=true,Text="訂正文を確認して反映(&M)",Enabled=false};
 readonly ListBox list=new ListBox();
 readonly TextBox original=new TextBox(),preview=new TextBox(),note=new TextBox();
 readonly Label info=new Label(),status=new Label();
 readonly Button accept=new Button(),undo=new Button(),save=new Button(),next=new Button();
 bool refreshing,dirty,refreshPreview;
 public string SavedName {get;private set;}
 public bool HasChanges {get{return dirty;}}
 readonly IVisitPlayback playback;
 readonly Button copyRecord=new Button{AutoSize=true,Enabled=false,Text="確認済みをコピー(&K)"};
 readonly ComboBox copyScope=new ComboBox{DropDownStyle=ComboBoxStyle.DropDownList,Width=250,AccessibleName="コピーする記録欄"};
 readonly Action<IDataObject> copySink;
 static void PutRecordOnClipboard(IDataObject data){Clipboard.SetDataObject(data,true);}
 internal static DataObject RecordData(string value){
  if(String.IsNullOrWhiteSpace(value))throw new ArgumentException("Empty record");
  var data=new DataObject();
  data.SetData(DataFormats.UnicodeText,false,value);
  data.SetData("ExcludeClipboardContentFromMonitorProcessing",false,new System.IO.MemoryStream(new byte[]{1,0,0,0},false));
  data.SetData("CanIncludeInClipboardHistory",false,new System.IO.MemoryStream(new byte[4],false));
  data.SetData("CanUploadToCloudClipboard",false,new System.IO.MemoryStream(new byte[4],false));
  return data;
 }
 string SelectedCopyText(){
  int field=copyScope.SelectedIndex;
  return field<0?"":field==0?draft.CopyRecordText():draft.CopyFieldText(field);
 }
 void UpdateCopyState(){copyRecord.Enabled=!Saving&&!String.IsNullOrWhiteSpace(SelectedCopyText());}
 void CopySelectedRecord(){
  if(Saving||refreshing||!copyRecord.Enabled)return;
  var value=SelectedCopyText();
  if(String.IsNullOrWhiteSpace(value)){UpdateCopyState();return;}
  try{
   copySink(RecordData(value));
   status.Text="確認済みの記録をコピーしました。業務システムの対象欄に貼り付けてください。"+(dirty?" 下書きは未保存です。":"");
  }catch(System.Runtime.InteropServices.ExternalException){
   status.Text="コピーできません。少し待ってから、もう一度押してください。";
  }catch(InvalidOperationException){
   status.Text="コピーできません。画面の記録は変更していません。";
  }catch(ArgumentException){
   status.Text="コピーできません。画面の記録は変更していません。";
  }
 }

 readonly Button previousRow=new Button{AutoSize=true,Text="前の発言(&F)"};
 readonly Button times=new Button{AutoSize=true,Visible=false,Enabled=false};
 int firstTime=-1,referenceStart=-1,returnFrom,returnTo;
 readonly HashSet<int> referenceLines=new HashSet<int>();
 readonly Button followingRow=new Button{AutoSize=true,Text="次の発言(&G)"};
 readonly Button replay=new Button{AutoSize=true,Text="聞き直す(&P)"};
 readonly Button compare=new Button{AutoSize=true,Visible=false};
 readonly Timer timer=new Timer();
 byte[] clip;
 bool playbackFault,playingExchange;
 System.Threading.CancellationTokenSource reading;
 readonly object audioLock=new object();
 byte[] pendingAudio;
 void StopClip(){
  if(reading!=null){
   reading.Cancel();
   lock(audioLock){
    if(pendingAudio!=null)Array.Clear(pendingAudio,0,pendingAudio.Length);
    pendingAudio=null;
   }
   replay.Enabled=false;replay.Text="取消中";
  }
  timer.Stop();
  if(!playbackFault&&reading==null&&exchangeLast>exchangeFirst)exchange.Enabled=true;
  if(clip==null)return;
  try{playback.Stop();}
  catch{
   playbackFault=true;exchange.Enabled=false;replay.Enabled=false;countMemo.Enabled=false;
   if(!Disposing&&!IsDisposed){
    Text="再生停止未確認　｜　"+Text;
    info.Text="再生停止を確認できません。音漏れに注意し、編集を保存して閉じてください。"+Environment.NewLine+
     info.Text.Replace("聞き直す（Alt+P）で音声を確認してください。","この画面では再生できません。");
   }
   status.Text="再生停止を確認できません。周囲への音漏れに注意し、編集を保存して画面を閉じてください。";
  }
  finally{Array.Clear(clip,0,clip.Length);clip=null;replay.Text=playbackFault?"再生停止未確認":"聞き直す(&P)";}
 }
 readonly Button exchange=new Button{AutoSize=true,Visible=false,Enabled=false};
 int exchangeFirst,exchangeLast;
 async void ToggleClip(bool together=false){
  if(Saving||refreshing)return;
  if(playbackFault)return;
  countMemo.Enabled=false;
  if(clip!=null||reading!=null){StopClip();return;}
  if(Id<1)return;
  int selected=Id;
  int first=exchangeFirst,last=exchangeLast;
  if(together&&(!exchange.Enabled||first>selected||last<selected||first>=last))return;
  var source=reading=new System.Threading.CancellationTokenSource();
  var token=source.Token;
  exchange.Enabled=false;replay.Text="照合取消(&P)";
  try{
   await System.Threading.Tasks.Task.Run(()=>{
    int start;
    var data=together?draft.ReadExchange(first,last,token):draft.ReadEvidence(selected,out start,token);
    lock(audioLock){
     if(token.IsCancellationRequested)Array.Clear(data,0,data.Length);
     else pendingAudio=data;
    }
   },token);
   if(token.IsCancellationRequested||IsDisposed||Disposing||selected!=Id)return;
   lock(audioLock){clip=pendingAudio;pendingAudio=null;}
   playingExchange=together;
   playback.Play(clip);
   timer.Interval=(clip.Length-44+31)/32+200;
   timer.Start();replay.Text="再生停止(&P)";
  }catch{
   if(token.IsCancellationRequested||IsDisposed||Disposing)return;
   StopClip();if(!playbackFault)status.Text="音声を照合または再生できません。原文と編集は保持しています。";
  }finally{
   lock(audioLock){
    if(pendingAudio!=null)Array.Clear(pendingAudio,0,pendingAudio.Length);
    pendingAudio=null;
   }
   reading=null;source.Dispose();
   if(!IsDisposed&&!Disposing&&!playbackFault&&clip==null){
    replay.Text="聞き直す(&P)";replay.Enabled=true;if(exchangeLast>exchangeFirst)exchange.Enabled=true;
   }
  }
 }
 protected override void Dispose(bool disposing){
  if(disposing){StopClip();timer.Dispose();}
  base.Dispose(disposing);
 }
 public VisitReviewForm(VisitDraft model):this(model,new VisitPlayback()){}
 public VisitReviewForm(VisitDraft model,IVisitPlayback output):this(model,output,PutRecordOnClipboard){}
 internal VisitReviewForm(VisitDraft model,IVisitPlayback output,Action<IDataObject> clipboardOutput){
  if(clipboardOutput==null)throw new ArgumentNullException("clipboardOutput");
  copySink=clipboardOutput;
  playback=output;
  timer.Tick+=(s,e)=>{
   if(clip==null)return;
   StopClip();
   if(playbackFault)return;
   if(!playingExchange&&Id>0&&draft.At(Id).CountMemo!=null&&!draft.Confirmed(Id)&&draft.Note(Id)==""){
    countMemo.Enabled=true;
    status.Text="音声と数字・単位が一致するときだけ、回数候補をメモへ移してください。";
   }
  };
  replay.Click+=(s,e)=>ToggleClip();
  exchange.Click+=(s,e)=>ToggleClip(true);
  Deactivate+=(s,e)=>StopClip();
  draft=model;
  Text="訪問記録　｜　5欄の下書き";
  Font=new Font("Yu Gothic UI",10);
  AutoScaleMode=AutoScaleMode.Font;
  MinimumSize=new Size(760,550);ClientSize=new Size(1070,690);
  var layout=new TableLayoutPanel{Dock=DockStyle.Fill,ColumnCount=2,RowCount=7,Padding=new Padding(12)};
  var viewport=new Panel{Dock=DockStyle.Fill,AutoScroll=true};
  Controls.Add(viewport);viewport.Controls.Add(layout);
  Action fit=()=>{
   int line=layout.Font.Height;
   bool narrow=viewport.ClientSize.Width<line*32;
   layout.MinimumSize=new Size(Math.Max(620,line*19),line*(narrow?45:38));
   viewport.AutoScrollMinSize=layout.MinimumSize;
   int width=Math.Max(layout.MinimumSize.Width,viewport.ClientSize.Width-SystemInformation.VerticalScrollBarWidth)-48;
   info.MaximumSize=status.MaximumSize=new Size(width,0);
   target.Width=Math.Max(240,line*12);
  };
  viewport.SizeChanged+=(s,e)=>fit();
  layout.FontChanged+=(s,e)=>fit();
  fit();
  layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,46));layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,54));
  layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
  layout.RowStyles.Add(new RowStyle(SizeType.Percent,65));
  layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
  layout.RowStyles.Add(new RowStyle(SizeType.Percent,35));
  for(int i=4;i<7;i++)layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
  info.Text="発言を選び、原文と話者を確認してください。未確認の項目も下書きに残ります。";
  if(draft.AtRecordingLimit)info.Text="録音上限に達しました。停止後の発言は含まれません。末尾と続きの記録をご確認ください。";
  if(draft.MissingTail)info.Text=(draft.AtRecordingLimit?"録音上限に到達。":"")+"末尾の字幕がありません。聞き直す（Alt+P）で音声を確認してください。";
  var header=new FlowLayoutPanel{Dock=DockStyle.Fill,AutoSize=true,FlowDirection=FlowDirection.TopDown,WrapContents=false};
  if(draft.SilentGroups>0){
   if(draft.At(draft.Count).DigitalSilence)info.Text=draft.AtRecordingLimit?"録音上限に到達。":"";
   info.Text+=(info.Text.Length==0?"":Environment.NewLine)+"無音の区間が"+draft.SilentGroups+"件あります。発言は確認できません。別の記録と照合してください。";
  }
  if(draft.LegacySignalCheck)info.Text+=draft.LegacySilentCount>0?"\r\n旧形式の字幕で無音と重なる発言が"+draft.LegacySilentCount+"件あります。以前の確認内容も照合してください。":"\r\n旧形式の字幕を含みます。";
  if(draft.ReopenedForReview>0)info.Text+="\r\n以前の反映なし "+draft.ReopenedForReview+"件を要確認に戻しました。否定・保留・転倒・曜日・意向などをご確認ください。";
  if(draft.ReopenedNight>0)info.Text+="\r\n夜間の回数と増減を照合できない "+draft.ReopenedNight+"件を要確認に戻しました。";
  info.AutoSize=true;header.Controls.Add(info);
  if(draft.ReopenedCorrections>0)info.Text+="\r\n元の希望を特定できない訂正が"+draft.ReopenedCorrections+"件あります。旧希望と訂正を未確認に戻しました。";
  var shortcuts=new FlowLayoutPanel{AutoSize=true,Dock=DockStyle.Fill};
  for(int n=0;n<jumps.Length;n++){
   int group=n;
   jumps[n]=new Button{AutoSize=true};
   jumps[n].Click+=(s,e)=>Jump(group);
   shortcuts.Controls.Add(jumps[n]);
  }
  priority.Click+=(s,e)=>NextPriority();
  shortcuts.Controls.Add(priority);
  outside.Click+=(s,e)=>NextOutside();
  shortcuts.Controls.Add(outside);
  header.Controls.Add(shortcuts);layout.Controls.Add(header,0,0);layout.SetColumnSpan(header,2);
  IndexJumps();
  list.Dock=DockStyle.Fill;list.HorizontalScrollbar=true;list.IntegralHeight=false;list.AccessibleName="発言と根拠時刻";list.TabIndex=0;
  layout.Controls.Add(list,0,1);
  foreach(TextBox box in new[]{original,preview}){
   box.PreviewKeyDown+=(s,e)=>{if(e.KeyData==Keys.Enter)e.IsInputKey=true;};
   box.Multiline=true;box.ReadOnly=true;box.Dock=DockStyle.Fill;box.ScrollBars=ScrollBars.Vertical;
  }
  original.AccessibleName="字幕原文。前後の発言行でEnterを押すとその原文へ移動";
  original.DoubleClick+=(s,e)=>GoToContext();
  original.KeyDown+=(s,e)=>{if(e.KeyCode==Keys.Enter){e.SuppressKeyPress=true;GoToContext();}};preview.AccessibleName="5欄の確認済み記録と未確認候補。空欄名または発言行を選びEnterで原文へ";
  preview.DoubleClick+=(s,e)=>GoToEvidence();
  preview.KeyDown+=(s,e)=>{if(e.KeyCode==Keys.Enter){e.SuppressKeyPress=true;GoToEvidence();}};
  layout.Controls.Add(preview,1,1);layout.SetRowSpan(preview,3);
  var audio=new FlowLayoutPanel{AutoSize=true,Dock=DockStyle.Fill};
  audio.Controls.Add(new Label{Text="原文と前後の音声",AutoSize=true});audio.Controls.Add(replay);audio.Controls.Add(compare);
  audio.Controls.Add(previousRow);audio.Controls.Add(followingRow);
  audio.Controls.Add(times);audio.Controls.Add(exchange);
  audio.SizeChanged+=(s,e)=>{
   int inner=audio.ClientSize.Width-exchange.Margin.Horizontal;
   if(inner>0&&exchange.MaximumSize.Width!=inner)exchange.MaximumSize=new Size(inner,0);
  };
  times.Click+=(s,e)=>{
   if(Saving||refreshing||!times.Enabled||!repeats.ContainsKey(Id))return;
   StopClip();
   contextLines.Clear();AddContext(true);original.Focus();original.Select(firstTime,0);original.ScrollToCaret();
   status.Text=(dirty?"未保存です。":"")+"同じ原文でも話者は未判定です。時刻の行でEnterを押し、発言を個別に確認してください。";
  };
  previousRow.Click+=(s,e)=>MoveRow(-1);
  followingRow.Click+=(s,e)=>MoveRow(1);
  compare.Click+=(s,e)=>{
   if(Saving||refreshing||Id<1)return;
   if(referenceStart>=0){
    StopClip();original.Focus();original.Select(referenceStart,0);original.ScrollToCaret();return;
   }
   int other=returnFrom==Id?returnTo:draft.ComparisonFor(Id);
   if(other>0){list.SelectedIndex=other-1;list.Focus();}
  };layout.Controls.Add(audio,0,2);
  layout.Controls.Add(original,0,3);
  var edit=new TableLayoutPanel{ColumnCount=2,RowCount=2,AutoSize=true,Dock=DockStyle.Fill};
  edit.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));edit.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,100));
  edit.Controls.Add(new Label{Text="訂正メモ（要確認に戻ります）",AutoSize=true},0,0);
  note.MaxLength=1500;note.Dock=DockStyle.Fill;note.AccessibleName="訂正メモ";
  var tools=new FlowLayoutPanel{AutoSize=true,Dock=DockStyle.Fill};
  for(int n=1;n<=5;n++)target.Items.Add(VisitDraft.Title(n));
  tools.Controls.Add(homeWish);
  homeWish.Click+=(s,e)=>{
   if(Saving||Id<1||!homeWish.Enabled)return;
   draft.ToggleHome(Id);Changed();
   status.Text=(draft.HomeConfirmed(Id)?"自宅で暮らす希望を本人欄に反映しました。":"自宅で暮らす希望を未確認に戻しました。")+"生活の変化は別に確認してください。未保存です。";
  };
  tools.Controls.Add(target);tools.Controls.Add(applyNote);tools.Controls.Add(countMemo);
  countMemo.Click+=(s,e)=>{
   if(!countMemo.Enabled||Saving||Id<1||draft.Confirmed(Id)||draft.Note(Id)!=""||draft.At(Id).CountMemo==null)return;
   countMemo.Enabled=false;
   note.Text=draft.At(Id).CountMemo;
   target.SelectedIndex=1;
   status.Text="回数候補をメモに入れました。未反映です。音声と照合し、必要なら訂正してください。";
   note.Focus();
  };
  edit.Controls.Add(tools,0,1);edit.SetColumnSpan(tools,2);
  target.SelectedIndexChanged+=(s,e)=>{
   applyNote.Enabled=false;
   if(refreshing||!target.Enabled||target.SelectedIndex<0||Id<1)return;
   string hold=draft.CorrectionHold(Id,target.SelectedIndex+1);
   if(target.SelectedIndex==2&&draft.HomeConfirmed(Id))hold="本人欄への訂正は、自宅希望の確認を戻してから反映してください。";
   applyNote.Enabled=hold==null;
   if(hold!=null)status.Text=hold;
   else if(VisitDraft.Change.IsMatch(draft.At(Id).Text))status.Text="元の希望と訂正メモを照合して反映してください。";
  };
  applyNote.Click+=(s,e)=>{
   if(!applyNote.Enabled||Id<1)return;
   try{draft.ApplyNote(Id,target.SelectedIndex+1,note.Text);Changed();status.Text="職員訂正として下書きに反映しました。未保存です。";}
   catch(InvalidOperationException){status.Text="反映できません。元の希望、話者、訂正内容を確認してください。";}
  };
  edit.Controls.Add(note,1,0);layout.Controls.Add(edit,0,4);layout.SetColumnSpan(edit,2);
  var bar=new FlowLayoutPanel{Dock=DockStyle.Fill,AutoSize=true};
  foreach(var b in new[]{accept,undo,next,save}){b.AutoSize=true;bar.Controls.Add(b);}
  bar.Controls.Add(reviewed);
  reviewed.Click+=(s,e)=>{
   if(Id<1||!draft.CanReviewOnly(Id))return;
   draft.ReviewOnly(Id);Changed();
   status.Text="この発言を確認済みにしました。5欄には反映していません。未保存です。";
  };
  bar.Controls.Add(revisions);
  revisions.Click+=(s,e)=>{
   if(Saving)return;
   StopClip();
   int selected=Id;
   Comparison=new SavedDraftForm(draft,spareMode?0:selected);
   Comparison.MemoRequested+=value=>{
    if(Saving||IsDisposed||spareMode||Id!=selected||draft.Confirmed(selected)||draft.Note(selected)!="")return;
    draft.Annotate(selected,value);
    Changed();
    status.Text="控えのメモを取り込みました。原文と反映先を確認してください。未保存です。";
   };
   if(Visible)using(Comparison)Comparison.ShowDialog(this);
  };
  undo.Text="確認を戻す(&U)";next.Text="次の候補(&N)";save.Text="下書きを保護保存(&S)";
  copyScope.Items.Add("全欄の確認済み記録");
  for(int n=1;n<=5;n++)copyScope.Items.Add(VisitDraft.Title(n));
  copyScope.SelectedIndexChanged+=(s,e)=>UpdateCopyState();
  copyScope.SelectedIndex=0;
  copyRecord.Click+=(s,e)=>CopySelectedRecord();
  bar.Controls.Add(copyScope);bar.Controls.Add(copyRecord);
  layout.Controls.Add(bar,0,5);layout.SetColumnSpan(bar,2);
  status.AutoSize=true;status.Text="下書きです。確定・外部送信は行いません。";layout.Controls.Add(status,0,6);layout.SetColumnSpan(status,2);
  list.SelectedIndexChanged+=(s,e)=>{StopClip();if(!refreshing){prioritySelection=0;ShowItem();}};
  note.TextChanged+=(s,e)=>{if(!refreshing&&Id>0){bool update=draft.Confirmed(Id)||draft.ReviewedOnly(Id)||draft.Note(Id)==""||String.IsNullOrWhiteSpace(note.Text);
   draft.Annotate(Id,note.Text);
   if(update)Changed();else{dirty=true;target.SelectedIndex=-1;applyNote.Enabled=false;status.Text="訂正メモは未保存です。"+(draft.CorrectionHold(Id,3)??"反映先を選んでください。");}}};
  accept.Click+=(s,e)=>ConfirmCurrent();
  undo.Click+=(s,e)=>{draft.Undo(Id);Changed();};
  next.Click+=(s,e)=>Advance();
  if(draft.IsSpare)SpareMode();
  else if(draft.HasSpare||draft.HasMultipleVersions)revisions.Visible=true;
  save.Click+=async(s,e)=>await SaveCurrent();
  FormClosing+=(s,e)=>{
   bool priorFault=playbackFault;
   StopClip();
   if(!priorFault&&playbackFault&&e.CloseReason==CloseReason.UserClosing){e.Cancel=true;return;}
   if(Saving){e.Cancel=true;status.Text="保存中です。完了まで画面を閉じずにお待ちください。";return;}if(dirty)e.Cancel=MessageBox.Show(this,"未保存の変更があります。保存せず閉じますか？","下書き",MessageBoxButtons.YesNo,MessageBoxIcon.Warning,MessageBoxDefaultButton.Button2)!=DialogResult.Yes;};
  for(int i=1;i<=draft.Count;i++)list.Items.Add(Line(i));
  if(draft.MissingTail)list.SelectedIndex=draft.Count-1;
  else if(!String.IsNullOrEmpty(draft.BaseRevision)&&!draft.IsSpare&&!draft.HasSpare&&!draft.HasMultipleVersions&&priorityIds.Count>0){
   list.SelectedIndex=priorityIds[0]-1;
   if(!playbackFault)ShowPriorityStatus(0,Id);
  }else list.SelectedIndex=0;
 }
 readonly Button[] jumps=new Button[4];
 readonly int[] masks=new int[4];
 readonly string[] labels={"訂正候補(&1)","否定・保留など(&2)","本人希望候補(&3)","家族希望候補(&4)"};
 int[] categories;
 bool[] scheduleOnly,earlyCheck;
 void IndexJumps(){
  categories=new int[draft.Count+1];
  scheduleOnly=new bool[draft.Count+1];earlyCheck=new bool[draft.Count+1];
  for(int i=1;i<=draft.Count;i++){
   var row=draft.At(i);
   string text=row.Text;
   if(VisitDraft.FrequencyRevision(text)||draft.SplitMember(row.Id)||row.TimeReply!=null||System.Text.RegularExpressions.Regex.IsMatch(text,"訂正|ではなく|言い直|間違|取り消"))categories[i]|=1;
   if(VisitDraft.WithdrawalMention(text))categories[i]|=3;
   bool correctionOrBoundary=row.TimeReply!=null||row.CheckEnd&&!row.MissingText&&
    System.Text.RegularExpressions.Regex.IsMatch(text,@"週\s*[0-9０-９一二三四五六七八九十]+(?:回|日)|転倒|服薬|薬を飲");
   if(correctionOrBoundary)categories[i]|=2;
   if(row.FamilyConcern||row.SuggestedField==0&&VisitDraft.NeedsAttention(text)||System.Text.RegularExpressions.Regex.IsMatch(text,"ではな|ません|ない|未定|未決|保留|検討|わから|分から|かもしれ|違いま|決めて|未確認|不明"))categories[i]|=2;
   scheduleOnly[i]=(categories[i]&2)!=0&&VisitDraft.ScheduleOnly(text);
   if(draft.ContextHold(i))categories[i]|=2;
   earlyCheck[i]=correctionOrBoundary||VisitDraft.PossibleFallHomophone(text)||VisitDraft.DecisionPending(text)||row.FamilyConcern||draft.ContextHold(i)||draft.LegacySilent(i)||(categories[i]&1)!=0||
    System.Text.RegularExpressions.Regex.IsMatch(text,@"訂正|未定|未決|保留|検討|決まって(?:い)?な|決まって(?:い)?ません|決めて|未確認|未聴取|聞き取れ|拒否|中止|延期|見送り|転倒|つま[ずづ]|躓|転ん|ふらつ|痛み|服薬|薬を飲|では(?:な|ありませ)|じゃ(?:な|ありませ)");
   if(!draft.ContextHold(i)&&row.SuggestedField==3)categories[i]|=4;
   if(row.SuggestedField==4)categories[i]|=8;
  }
  UpdateJumps();
 }
 int Mask(int i){return BaseMask(i)|(draft.HomePending(i)?4:0);}
 int BaseMask(int i){if(draft.CountAlert(i)||draft.LifeAlert(i))return categories[i]|2|(draft.Note(i)==""?0:1);return draft.Confirmed(i)||draft.ReviewedOnly(i)?0:categories[i]|(draft.Note(i)==""?0:1);}
 readonly List<int> attentionOrder=new List<int>();
 readonly Dictionary<int,string> occurrence=new Dictionary<int,string>();
 readonly Dictionary<int,List<int>> repeats=new Dictionary<int,List<int>>();
 void OrderAttention(){
  var groups=new Dictionary<string,List<int>>(StringComparer.Ordinal);
  var rounds=new List<List<int>>();
  attentionOrder.Clear();occurrence.Clear();repeats.Clear();
  // Navigation only. Identical text does not establish speaker or intent.
  var pendingText=new Dictionary<string,List<int>>(StringComparer.Ordinal);
  for(int i=1;i<=draft.Count;i++){
   if((Mask(i)&2)==0&&(draft.Confirmed(i)||draft.ReviewedOnly(i)))continue;
   string key=draft.At(i).Text;
   List<int> ids;
   if(!pendingText.TryGetValue(key,out ids))pendingText.Add(key,ids=new List<int>());
   ids.Add(i);
  }
  foreach(var ids in pendingText.Values)if(ids.Count>1)foreach(int id in ids)repeats.Add(id,ids);
  for(int i=1;i<=draft.Count;i++){
   if((Mask(i)&2)==0)continue;
   var row=draft.At(i);
   string key=row.Text;
   List<int> same;
   if(!groups.TryGetValue(key,out same)){same=new List<int>();groups.Add(key,same);}
   if(same.Count==rounds.Count)rounds.Add(new List<int>());
   rounds[same.Count].Add(i);same.Add(i);
  }
  foreach(var round in rounds){
   foreach(int id in round)if(earlyCheck[id])attentionOrder.Add(id);
   foreach(int id in round)if(!earlyCheck[id]&&!scheduleOnly[id])attentionOrder.Add(id);
   foreach(int id in round)if(!earlyCheck[id]&&scheduleOnly[id])attentionOrder.Add(id);
  }
  foreach(var same in groups.Values)for(int n=0;n<same.Count;n++){

   occurrence[same[n]]=same.Count==1?"":"　同文 "+(n+1)+"/"+same.Count+"（話者・前後は別に確認）";
  }
  jumps[1].Text+="／"+groups.Count+"種類";
 }
 readonly Button priority=new Button{AutoSize=true,AccessibleName="優先候補を発言順に移動。確認状態は変更しません"};
 readonly List<int> priorityIds=new List<int>();
 readonly List<int> outsideIds=new List<int>();
 readonly Button outside=new Button{AutoSize=true,AccessibleName="優先外の未確認を発言順に移動。確認状態は変更しません"};
 void NextOutside(){
  if(Saving||refreshing||playbackFault||outsideIds.Count==0)return;
  int index=outsideIds.BinarySearch(Id);
  index=index<0?~index:index+1;
  if(index>=outsideIds.Count)index=0;
  prioritySelection=0;
  int id=outsideIds[index];
  list.SelectedIndex=id-1;list.Focus();
  if(!playbackFault)status.Text=(dirty?"未保存です。":"")+"優先外の未確認 "+(index+1)+"/"+outsideIds.Count+"　#"+id+"　原文と話者を確認してください。";
 }
 int prioritySelection;
 void NextPriority(){
  if(Saving||refreshing||playbackFault||priorityIds.Count==0)return;
  int index=priorityIds.BinarySearch(Id);
  index=index<0?~index:index+1;
  if(index>=priorityIds.Count)index=0;
  int id=priorityIds[index];
  list.SelectedIndex=id-1;list.Focus();
  if(playbackFault)return;
  prioritySelection=id;
  ShowPriorityStatus(index,id);
 }
 void ShowPriorityStatus(int index,int id){
  if(!accept.Enabled&&!reviewed.Enabled&&!spareMode&&!draft.Confirmed(id)){
   status.Text=(dirty?"未保存です。":"")+"優先対象 残り"+priorityIds.Count+"件　#"+id+
    "　原文を確認し、不明なら保留のまま下書きを保護保存できます（Alt+S）。";
   return;
  }
  status.Text=(dirty?"未保存です。":"")+"優先候補 "+(index+1)+"/"+priorityIds.Count+"　#"+id+"　全発言は一覧に残っています。";
 }
 string prioritySummary="";
 void UpdateJumps(){
  priorityIds.Clear();outsideIds.Clear();
  Array.Clear(masks,0,masks.Length);
  for(int i=1;i<=draft.Count;i++){
   int mask=Mask(i);
   var row=draft.At(i);
   if(draft.ContextHold(i)||draft.LegacySilent(i)||mask!=0||(!draft.Confirmed(i)&&!draft.ReviewedOnly(i)&&(row.CheckEnd||row.SuggestedField>0)))priorityIds.Add(i);
   else if(!draft.Confirmed(i)&&!draft.ReviewedOnly(i))outsideIds.Add(i);
   for(int n=0;n<4;n++)if((mask&(1<<n))!=0)masks[n]++;
  }
  for(int n=0;n<4;n++){
   jumps[n].Text=labels[n]+" "+masks[n]+"件";
   jumps[n].Enabled=masks[n]>0;
   if(n==3)OrderAttention();
  }
  priority.Enabled=priorityIds.Count>0;
  priority.Text="優先を順に(&5) "+priorityIds.Count+"件";
  outside.Enabled=outsideIds.Count!=0;
  outside.Text="優先外の未確認(&6) "+outsideIds.Count+"件";
  int again=0;
  foreach(int id in priorityIds)if(draft.Confirmed(id)||draft.ReviewedOnly(id))again++;
  int pending=priorityIds.Count-again;
  prioritySummary="優先 "+priorityIds.Count+"件（未確認 "+pending+"件・再確認 "+again+"件）　優先外の未確認 "+outsideIds.Count+"件";
  priority.AccessibleDescription=prioritySummary;

 }
 // Only track navigation within this form. Never mark a draft item reviewed here.
 readonly HashSet<int> attentionShown=new HashSet<int>();
 void Jump(int group){
  if(Saving||refreshing||playbackFault)return;
  prioritySelection=0;
  if(group==1&&attentionOrder.Count>0){
   int index=attentionOrder.FindIndex(i=>!attentionShown.Contains(i));
   bool wrapped=index<0;
   if(wrapped){attentionShown.Clear();index=0;}
   int id=attentionOrder[index];
   list.SelectedIndex=id-1;list.Focus();
   if(playbackFault)return;
   attentionShown.Add(id);
   status.Text=(dirty?"未保存です。":"")+(wrapped?"先頭に戻りました。":"")+"異なる文を先に表示 "+(index+1)+"/"+attentionOrder.Count+"　#"+id+occurrence[id];
   return;
  }
  for(int k=1;k<=draft.Count;k++){
   int i=(Id-1+k)%draft.Count+1;
   if((Mask(i)&(1<<group))==0)continue;
   list.SelectedIndex=i-1;list.Focus();
   if(playbackFault)return;
   status.Text=(dirty?"未保存です。":"")+"未確認の候補 #"+i+"　原文と話者を確認してください。件数には重複があります。";
   return;
  }
 }
 int Id{get{return list.SelectedIndex+1;}}
 internal static bool VisitTimeCorrectionNeedsReview(string text){
  if(String.IsNullOrEmpty(text))return false;
  const string correctedClock=@"(?:(?:午前|午後)[ 　]*)?(?:[0-9０-９]{1,2}|[一二三四五六七八九十]{1,3})[ 　]*時(?:[ 　]*(?:半|[0-9０-９一二三四五六七八九十]{1,3}[ 　]*分))?";
  const string visit=@"(?:次回の|次の|明日の|本日の)?(?:訪問(?:介護|看護)?|来所|面談|通所)(?:の(?:開始)?(?:時刻|時間)|の予定)?(?:は|が|を)";
  return System.Text.RegularExpressions.Regex.IsMatch(text,visit+@"[^。！？\r\n]{0,72}(?:ではなく|じゃなく)[、, 　]{0,5}"+correctedClock+@"(?!間)");
 }
 string Line(int i){
  var a=draft.At(i);
  if(draft.ContextHold(i))return "話者・内容要確認  #"+i+"  "+a.Time+"  直前の質問が無音"+(draft.Confirmed(i)?"　以前の反映あり":"");
  if(draft.LegacySilent(i))return "旧字幕・無音を再確認  #"+i+"  "+a.Time+(draft.Confirmed(i)?"　以前の反映あり":"");
  if(draft.ReviewedOnly(i))return "確認済・反映なし  #"+i+"  "+a.Time+"  "+a.Reason;
  if(draft.AppliedField(i)>0)return "職員訂正  #"+i+"  "+a.Time+"  "+VisitDraft.Title(draft.AppliedField(i));
  return (!draft.Confirmed(i)&&VisitTimeCorrectionNeedsReview(a.Text)?"訪問時刻要確認　":"")+(draft.HomePending(i)?"自宅希望・話者要確認　":"")+(draft.CountAlert(i)?"回数要確認":draft.LifeAlert(i)?"生活変化要確認":draft.Confirmed(i)?"確認済":draft.Note(i)!=""?"訂正メモ":"未確認")+"  #"+i+"  "+a.Time+"  "+(a.SuggestedField==0?a.Reason:VisitDraft.Title(a.SuggestedField));
 }
 void FindBlankEvidence(int field){
  if(Saving||refreshing||playbackFault||draft.Field(field).Length!=0)return;
  string title=VisitDraft.Title(field);
  for(int i=1;i<=draft.Count;i++){
   var row=draft.At(i);
   bool candidate=!draft.ContextHold(i)&&!draft.LegacySilent(i)&&row.SuggestedField==field&&!draft.Confirmed(i)&&!draft.ReviewedOnly(i);
   if(!candidate&&!(field==3&&draft.HomePending(i))&&!(field==2&&(draft.LifeAlert(i)||draft.CountAlert(i))))continue;
   list.SelectedIndex=i-1;list.Focus();
   if(!playbackFault)status.Text=(dirty?"未保存です。":"")+title+"の確認候補 #"+i+"。原文と話者を確認してください。";
   return;
  }
  status.Text=(dirty?"未保存です。":"")+title+"の候補は見つかりません。空欄のまま下書きを保存できます。";
 }
 void GoToEvidence(){
  string text=preview.Text;
  int pos=preview.SelectionStart;
  if(pos<0||pos>text.Length)return;
  int start=pos==0?0:text.LastIndexOf('\n',pos-1)+1;
  int end=text.IndexOf('\n',start);
  if(end<0)end=text.Length;
  string line=text.Substring(start,end-start).TrimEnd('\r');
  if(line.StartsWith("下書きに反映 ",StringComparison.Ordinal)){
   for(int field=1;field<=5;field++){
    string name=VisitDraft.Title(field);
    int offset=line.IndexOf(name,StringComparison.Ordinal);
    if(offset>=0&&pos-start>=offset&&pos-start<offset+name.Length){
     FindBlankEvidence(field);return;
    }
   }
   return;
  }
  var match=System.Text.RegularExpressions.Regex.Match(line,@"\A(?:【[^】]+】|訂正を未確認 |未決定の可能性 )#([0-9]+) ");
  int id;
  if(!match.Success||!int.TryParse(match.Groups[1].Value,out id)||id<1||id>draft.Count)return;
  list.SelectedIndex=id-1;list.Focus();
 }
 void MoveRow(int step){
  int destination=Id+step;
  if(destination<1||destination>draft.Count)return;
  list.SelectedIndex=destination-1;list.Focus();
  status.Text=(dirty?"未保存です。":"")+"選択中 #"+destination+" の発言だけが確認・訂正の対象です。";
 }
 readonly Dictionary<int,int> contextLines=new Dictionary<int,int>();
 void GoToContext(){
  if(Saving||refreshing||Id<1)return;
  int pos=original.SelectionStart;
  if(pos<=0||pos>original.TextLength)return;
  int start=original.Text.LastIndexOf((char)10,pos-1)+1;
  int destination;
  if(contextLines.TryGetValue(start,out destination)){
   if(referenceLines.Contains(start)){returnFrom=destination;returnTo=Id;}
   MoveRow(destination-Id);
  }
 }
 // Include a contiguous scheduling exchange as references only, never as attributed facts.
 static bool WeeklyText(string text){
  return System.Text.RegularExpressions.Regex.IsMatch(text,@"週\s*(?:に|あたり|当たり)?\s*[0-9０-９一二三四五六七八九十]+\s*(?:回|日|度)");
 }
 bool ScheduleLine(int id){
  var row=draft.At(id);
  return !row.CheckEnd&&!draft.LegacySilent(id)&&!draft.ContextHold(id)&&
   (WeeklyText(row.Text)||VisitDraft.DecisionPending(row.Text)||
    System.Text.RegularExpressions.Regex.IsMatch(row.Text,"[月火水木金土日]曜|平日|週末|隔週"));
 }
 int ScheduleReach(int step){
  if(!ScheduleLine(Id))return 0;
  int prior=Id,reach=0;
  bool weekly=WeeklyText(draft.At(Id).Text);
  for(int n=1;n<=6;n++){
   int id=Id+n*step;
   if(id<1||id>draft.Count||!ScheduleLine(id))break;
   var first=draft.At(Math.Min(id,prior));var second=draft.At(Math.Max(id,prior));
   int gap=second.StartByte-first.EndByte;
   if(gap<0||gap>5*32000||Math.Abs(draft.At(id).StartByte-draft.At(Id).StartByte)>45*32000)break;
   if(WeeklyText(draft.At(id).Text))weekly=true;
   prior=id;reach=n;
  }
  return weekly?reach:0;
 }
 static string RangeCaption(int first,int last){return "#"+first+"～"+last+(last>=1000?Environment.NewLine:" ")+"再生(&L)";}
 string contextBase; void AddContext(bool expanded){
  var focus=draft.At(Id);
  int radius=VisitDraft.NeedsAttention(focus.Text)?3:1;
  var text=new System.Text.StringBuilder(contextBase);
  referenceStart=-1;referenceLines.Clear();
  if(returnFrom!=Id){returnFrom=returnTo=0;}
  if(returnFrom==Id){
   compare.Visible=compare.Enabled=true;compare.Text="訂正 #"+returnTo+" に戻る(&J)";
  }else{
   foreach(int k in draft.FrequencyReferences(Id)){
    if(referenceStart<0){
     text.Append("\r\n―― 同じサービスの回数（話者・対応は未確認）Enterで移動、Alt+Jで戻る");
     referenceStart=text.Length+2;
     compare.Visible=compare.Enabled=true;compare.Text="回数の原文へ(&J)";
    }
    referenceLines.Add(text.Length+2);
    contextLines.Add(text.Length+2,k);
    text.Append(Adjacent(k,"参考"));
   }
  }
  text.Append("\r\n―― 前後の原文（参考のみ・話者は未判定）行でEnterを押すと移動");
  int left=ScheduleReach(-1),right=ScheduleReach(1);
  exchangeFirst=Id-left;exchangeLast=Id+right;
  int span=draft.At(exchangeLast).EndByte-draft.At(exchangeFirst).StartByte;
  if(left+right<2||span<=0||span>77*32000)exchangeFirst=exchangeLast=0;
  if(exchangeLast>exchangeFirst&&!playbackFault){
   exchange.Text=RangeCaption(exchangeFirst,exchangeLast);
   exchange.AccessibleName="回数の前後を続けて聞く。発言 "+exchangeFirst+" から "+exchangeLast+" まで";
   exchange.Visible=true;exchange.Enabled=reading==null&&clip==null;
  }
  for(int delta=-Math.Max(left,radius);delta<=Math.Max(right,radius);delta++){
   int k=Id+delta;
   if(delta==0||k<1||k>draft.Count||contextLines.ContainsValue(k))continue;
   int distance=Math.Abs(delta);
   if(distance>(delta<0?left:right)&&distance>1&&Math.Abs(draft.At(k).StartByte-focus.StartByte)>15*32000)continue;
   string label=distance==1?(delta<0?"直前":"直後"):distance+(delta<0?"件前":"件後");
   contextLines.Add(text.Length+2,k);
   text.Append(Adjacent(k,label));
  }
  List<int> same;
  if(repeats.TryGetValue(Id,out same)){
   if(!expanded&&!occurrence.ContainsKey(Id)){times.Text="同文の時刻 "+same.Count+"件(&T)";times.Visible=times.Enabled=true;original.Text=text.ToString();return;}
   text.Append("\r\n―― 同文の未確認・再確認時刻（話者は未判定・Enterで移動）");
   firstTime=text.Length+2;
   foreach(int k in same){
    contextLines.Add(text.Length+2,k);
    text.Append("\r\n").Append(k==Id?"選択中 ":"移動　 ").Append("#").Append(k).Append(" ").Append(draft.At(k).Time);
    if(draft.Note(k)!="")text.Append("　訂正メモあり");
    if(draft.At(k).CheckEnd)text.Append("　末尾要確認");
    if(draft.Confirmed(k)||draft.ReviewedOnly(k))text.Append("　再確認");
    if(expanded&&k!=Id){
     if(k>1){contextLines.Add(text.Length+2,k-1);text.Append(Adjacent(k-1,"　直前"));}
     if(k<draft.Count){contextLines.Add(text.Length+2,k+1);text.Append(Adjacent(k+1,"　直後"));}
    }
   }
   times.Text="同文の時刻 "+same.Count+"件(&T)";
   times.Visible=times.Enabled=true;
  }
  original.Text=text.ToString();
 }
 string Adjacent(int id,string label){
  if(id<1||id>draft.Count)return "";
  var row=draft.At(id);
  return "\r\n"+label+" #"+id+" "+row.Time+"　"+row.Text;
 }
 void ShowItem(){
  if(Id<1)return;
  var a=draft.At(Id);
  refreshing=true;
  try{
   int pairEnd=draft.PlaybackPairEnd(Id);
   string context=pairEnd!=0?"":draft.PlaybackEnd(Id)>a.EndByte+64000?"（次の区間も最大15秒再生）":"";
   string hold=draft.Confirmed(Id)?null:draft.CorrectionHold(Id,3);
   if(!playbackFault&&a.CountMemo!=null&&draft.Note(Id)=="")context+=draft.Confirmed(Id)?"　回数も記すには「確認を戻す」後に聞き直してください。":"　聞き直し後に回数候補をメモへ移せます。";
   original.Text=(draft.LegacySilent(Id)?"旧字幕の時刻は無音です。別の記録と照合してください。\r\n":"")+"選択中 #"+Id+" "+a.Time+"　"+(hold??a.Reason)+context+"\r\n"+(a.UnsupportedTranscript==null?a.Text:"未確認の認識原文　"+a.UnsupportedTranscript)+(a.Summary==null?"":"\r\n反映候補（時刻は字幕の先頭）　"+a.Summary);
   if(draft.TimePairEnd(Id)!=0||draft.SplitMember(Id))original.Text+=(pairEnd==0?"\r\n前後を個別に聞き直してください。":"\r\n聞き直す（Alt+P）で #"+(pairEnd-1)+" と #"+pairEnd+" を続けて再生します。")+(draft.TimePairEnd(Id)!=0?"\r\n時刻の訂正候補です。予定の確定は別途確認してください。":"\r\n頻度の言い直し候補です。前後の話者とサービスを確認してください。");
   int other=draft.ComparisonFor(Id);
   compare.Visible=compare.Enabled=other>0;
   if(other>0){
    var pair=draft.At(other);
    string label=other<Id?"元の希望":"訂正";
    compare.Text=label+"へ(&J)";
    original.Text+="\r\n比較候補　"+label+" #"+other+" "+pair.Time+"　"+pair.Text+
     "\r\n同じ人の同じ希望か確認してください。選択中の発言だけを再生します。";
   }
   contextLines.Clear();
   exchange.Visible=exchange.Enabled=false;exchangeFirst=exchangeLast=0;
   times.Visible=times.Enabled=false;firstTime=-1;
   previousRow.Enabled=Id>1;followingRow.Enabled=Id<draft.Count;
   if(draft.Count>1){
    contextBase=original.Text;AddContext(false);
    original.Select(0,0);original.ScrollToCaret();
   }
   if(note.Text!=draft.Note(Id))note.Text=draft.Note(Id);
   countMemo.Enabled=false;
   homeWish.Visible=a.HomeWish!=null;
   homeWish.Enabled=(!draft.LegacySilent(Id)||draft.HomeConfirmed(Id))&&a.HomeWish!=null&&draft.AppliedField(Id)!=3;
   homeWish.Text=draft.HomeConfirmed(Id)?"自宅希望の確認を戻す(&W)":"本人の自宅希望と確認(&W)";
   countMemo.Visible=a.CountMemo!=null&&draft.Note(Id)==""&&!draft.Confirmed(Id);
   countMemo.Text=a.CountLabel+"をメモへ(&K)";
   accept.Text=(a.CountUncertain&&a.SuggestedField==2?"増減だけ確認":a.SuggestedField>0?VisitDraft.Title(a.SuggestedField)+"を確認":"要確認")+"(&A)";
   if(draft.ContextHold(Id)){
    contextLines.Clear();referenceLines.Clear();referenceStart=firstTime=-1;times.Visible=times.Enabled=false;compare.Visible=compare.Enabled=false;
    original.Text="選択中 #"+Id+" "+a.Time+"　直前の質問が無音です。話者と内容を確認してください。\r\n"+a.Text+context;
    accept.Text="要確認(&A)";
   }
   if(!draft.Confirmed(Id)&&!draft.ReviewedOnly(Id)&&draft.AppliedField(Id)==0&&VisitTimeCorrectionNeedsReview(a.Text))original.Text+="\r\n訪問時刻要確認：訂正前と訂正後の時刻を音声で確認してください。予定は自動で確定しません。";
    accept.Enabled=!draft.ContextHold(Id)&&!draft.LegacySilent(Id)&&hold==null&&a.SuggestedField>0&&draft.Note(Id)==""&&!draft.Confirmed(Id);
   reviewed.Enabled=draft.CanReviewOnly(Id);
   undo.Enabled=draft.Confirmed(Id)||draft.ReviewedOnly(Id);
   target.Enabled=!draft.LegacySilent(Id)&&hold==null&&!a.CheckEnd&&draft.Note(Id)!=""&&!draft.Confirmed(Id);
   target.SelectedIndex=draft.AppliedField(Id)-1;applyNote.Enabled=false;
   if(preview.TextLength==0||refreshPreview){
    preview.Text=prioritySummary+"\r\n空欄名または発言行を選び、Enterまたはダブルクリックで原文へ\r\n"+draft.Preview(true).Replace("\n","\r\n");
    refreshPreview=false;
   }
  }finally{refreshing=false;}
 }
 void Changed(){
  UpdateCopyState();
  UpdateJumps();
  refreshPreview=true;
  dirty=true;status.Text="未保存です。訂正メモは原文と別に保存し、5欄には自動反映しません。";
  refreshing=true;int ix=list.SelectedIndex;
  try{list.BeginUpdate();for(int i=1;i<=draft.Count;i++)if((string)list.Items[i-1]!=Line(i))list.Items[i-1]=Line(i);list.SelectedIndex=ix;}
  finally{list.EndUpdate();refreshing=false;}
  ShowItem();
 }
 void ConfirmCurrent(){
  if(!accept.Enabled)return;
    try{
   bool follow=prioritySelection==Id;
   draft.Confirm(Id,draft.At(Id).SuggestedField);
   Changed();
   if(playbackFault)return;
   if(!follow){Advance();return;}
   if(priorityIds.Contains(Id)){status.Text="未保存です。この発言にはまだ確認事項があります。";return;}
   prioritySelection=0;
   if(priorityIds.Count==0){status.Text="未保存です。優先候補は一巡しました。全発言は一覧で確認できます。";return;}
   NextPriority();
  }
  catch(InvalidOperationException){status.Text="元の本人希望と訂正内容を確認してください。自動では置き換えません。";}
 }
 void Advance(){
  prioritySelection=0;
  for(int k=1;k<=draft.Count;k++){
   int i=(Id-1+k)%draft.Count+1;
   if(!draft.ContextHold(i)&&!draft.LegacySilent(i)&&draft.At(i).SuggestedField>0&&!draft.Confirmed(i)&&draft.Note(i)==""){list.SelectedIndex=i-1;return;}
  }
  status.Text=(dirty?"未保存です。":"")+"候補は一巡しました。要確認の発言は一覧に残っています。";
 }
 bool spareMode;
 void SpareMode(){
  spareMode=true;revisions.Visible=true;
  save.Text="競合控えを保護保存(&S)";
  status.Text="競合控えです。通常の下書きには反映されません。";
 }
 public bool Saving{get;private set;}
 async System.Threading.Tasks.Task SaveCurrent(){
  if(Saving)return;
  StopClip();
  Saving=true;
  string previousSave=draft.BaseRevision;
  SavedName=null;
  var previous=ActiveControl;
  var panel=Controls[0];
  status.Text="音声と字幕を照合して保護保存しています。完了までお待ちください。";
  int checkedGroups=0;
  Action progress=()=>System.Threading.Interlocked.Increment(ref checkedGroups);
  var pulse=new System.Windows.Forms.Timer{Interval=300};
  pulse.Tick+=(sender,args)=>{
   int n=System.Threading.Volatile.Read(ref checkedGroups);
   if(Saving&&!IsDisposed&&n>0)status.Text="音声と字幕を照合中（"+n+"区間確認済み）。保存が終わるまで閉じないでください。";
  };
  panel.Enabled=false;
  try{
   pulse.Start();
   string name=await System.Threading.Tasks.Task.Run(()=>spareMode?draft.SaveSpareFromForm(previousSave,progress):draft.SaveFromForm(previousSave,progress));
   SavedName=name;dirty=false;
   if(!IsDisposed)Text=(playbackFault?"再生停止未確認　｜　":"")+(spareMode?"【競合控え・未統合】":draft.HasMultipleVersions?"【複数の保存版あり・Alt+Bで比較】":"")+
    "訪問記録　面談 "+System.IO.Path.GetFileName(draft.CurrentFolder).PadRight(8).Substring(0,8)+"　保存版 "+name.Substring(6,8);
   if(!IsDisposed&&draft.HasMultipleVersions)revisions.Visible=true;
   if(!IsDisposed)status.Text=name==previousSave?(spareMode?"競合控えと一致しました。通常の下書きには未反映です。":"開いている保存版と一致しました。新しい版は作成していません。"+draft.PendingNotice()):spareMode?"競合控えを保護保存しました。通常の下書きには未反映です。":"下書きを保護保存しました。"+draft.PendingNotice()+"。";
  }catch(VisitDraft.RevisionConflict){ SpareMode();
   dirty=true;
   if(!IsDisposed)status.Text="保存保留。保存済みの版が変わりました。比較するか、閉じる前に「競合控えを保護保存」を押してください。";
  }catch(Exception ex){
   dirty=true;
   string cause="保存先と空き容量を確認してください。";
   if(ex is System.IO.InvalidDataException||ex is System.Security.Cryptography.CryptographicException)
    cause="記録の一致や保護を確認できません。管理担当に連絡してください。";
   else if(ex is UnauthorizedAccessException)cause="保存先へのアクセスが拒否されました。管理担当に連絡してください。";
   else if(ex is System.IO.IOException&&(ex.HResult==unchecked((int)0x80070020)||ex.HResult==unchecked((int)0x80070021)))
    cause="記録が使用中です。処理が終わってから再度保存してください（Alt+S）。";
   if(!IsDisposed)status.Text="保存できませんでした。画面を閉じずにお待ちください。"+cause;
  }finally{
   pulse.Dispose(); Saving=false;
   if(!IsDisposed){
    panel.Enabled=true;
    if(previous!=null&&previous.CanFocus)previous.Focus();
   }
  }
 }
}








