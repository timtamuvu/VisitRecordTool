using System;
using System.IO;
using System.Linq;
using System.Drawing;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using System.Windows.Forms;
public sealed class SavedDraftForm:Form {
 readonly ComboBox choices=new ComboBox{DropDownStyle=ComboBoxStyle.DropDownList,Width=660,AccessibleName="面談と下書きの保存日時"};
 readonly Button open=new Button{Text="選択した下書きを照合して開く(&O)",AutoSize=true,Enabled=false};
 readonly Label status=new Label{AutoSize=true};
 bool busy;
 readonly Button cancelRead=new Button{AutoSize=true,Text="照合を中止(&C)",Visible=false,DialogResult=DialogResult.None};
 readonly string root;
 public VisitReviewForm Review{get;private set;}
 sealed class Item {
  public string Folder,Name,Label;
  public long Timestamp;
  public override string ToString(){return Label;}
 }
 readonly VisitDraft editing;
 readonly TextBox diff=new TextBox{ReadOnly=true,Multiline=true,ScrollBars=ScrollBars.Vertical,Width=660,Height=300,AccessibleName="編集中と保存版の違い"};
 readonly Button take=new Button{AutoSize=true,Visible=false,Enabled=false};
 int focusId;
 VisitDraft checkedSpare;
 internal event Action<string> MemoRequested;
 internal SavedDraftForm(VisitDraft current,int id):this(current.CurrentFolder,current){
  focusId=id;
  take.Click+=(s,e)=>{
   if(busy||!take.Enabled||checkedSpare==null||MemoRequested==null)return;
   take.Enabled=false;
   MemoRequested(checkedSpare.Note(focusId));
   if(Visible)Close();
  };
 }
 void ResetComparison(){checkedSpare=null;take.Enabled=false;take.Visible=false;diff.Clear();}
 public SavedDraftForm(string location):this(location,null){}
 SavedDraftForm(string location,VisitDraft current){
  editing=current;
  root=Path.GetFullPath(location);
  Text="訪問記録　｜　保存した下書き";
  ClientSize=new Size(720,230);Font=new Font("Yu Gothic UI",10);
  var layout=new FlowLayoutPanel{Dock=DockStyle.Fill,AutoScroll=true,FlowDirection=FlowDirection.TopDown,WrapContents=false,Padding=new Padding(15)};
  Controls.Add(layout);
  layout.Controls.Add(new Label{AutoSize=true,Text="日時は端末のファイル情報です。選択した版より新しい訂正がある場合があります。"});
  layout.Controls.Add(choices);layout.Controls.Add(open);layout.Controls.Add(cancelRead);layout.Controls.Add(status);
  if(editing!=null){
   Text="同じ面談の保存版と比較";
   open.Text="選択した版と比較(&O)";
   ClientSize=new Size(720,540);
   layout.Controls.Add(take);layout.Controls.Add(diff);
  }
  choices.SelectedIndexChanged+=(s,e)=>{ResetComparison();open.Enabled=!busy&&choices.SelectedIndex>=0;var choice=choices.SelectedItem as Item;
   status.Text=choice!=null&&choice.Name==null?"字幕から開きます。未保存の訂正や確認状態は復元できません。":"面談と保存日時を確認してください。";};
  open.Click+=async(s,e)=>await LoadDraft();
  FormClosing+=(s,e)=>{if(busy)e.Cancel=true;};
  Reload();
 }
 // Only a candidate. Full protected audio and stage verification happens on explicit open.
 static bool OriginalOnly(string dir){
  if(!File.Exists(Path.Combine(dir,"complete.dpapi"))||!File.Exists(Path.Combine(dir,"stage-000000.dpapi")))return false;
  if(Directory.EnumerateFileSystemEntries(dir,"spare-*").Any(p=>!VisitSession.DraftFragment(Path.GetFileName(p)))||Directory.EnumerateFileSystemEntries(dir,"draft-*").Any(p=>!VisitSession.DraftFragment(Path.GetFileName(p)))||
     Directory.EnumerateFileSystemEntries(dir,"record-*").Any()||
     Directory.EnumerateFileSystemEntries(dir,"interrupted*").Any())return false;
  if(VisitSession.MissingStages(dir))return false;
  return Directory.GetFiles(dir,"hold-*.dpapi").Length==Directory.GetFiles(dir,"claim-*.dpapi").Length;
 }
 sealed class ChangedList:IOException{}
 static System.Collections.Generic.IEnumerable<string> Revisions(string dir){
   if((File.GetAttributes(dir)&FileAttributes.ReparsePoint)!=0)throw new IOException();
    foreach(string file in Directory.EnumerateFiles(dir,"draft-*.dpapi").Concat(Directory.EnumerateFiles(dir,"spare-*.dpapi"))){
     string name=Path.GetFileNameWithoutExtension(file);
     if(!Regex.IsMatch(name,@"\A(?:draft|spare)-[a-f0-9]{32}\z")||(File.GetAttributes(file)&FileAttributes.ReparsePoint)!=0)continue;
     yield return file;
    }
 }
 static void VerifyList(string folder,System.Collections.Generic.Dictionary<string,long> listed){
  int count=0;
  foreach(string file in Revisions(folder)){
   long stamp;
   if(!listed.TryGetValue(Path.GetFileNameWithoutExtension(file),out stamp)||File.GetLastWriteTimeUtc(file).Ticks!=stamp)throw new ChangedList();
   count++;
  }
  if(count!=listed.Count)throw new ChangedList();
 }
 void Reload(){
  choices.Items.Clear();open.Enabled=false;
  try{
   if((File.GetAttributes(root)&FileAttributes.ReparsePoint)!=0)throw new IOException();
   var all=new System.Collections.Generic.List<Item>();
   foreach(string dir in editing==null?Directory.EnumerateDirectories(root):new[]{root}){
    string id=Path.GetFileName(dir);
    if(!Regex.IsMatch(id,@"\A[a-f0-9]{32}\z")||(File.GetAttributes(dir)&FileAttributes.ReparsePoint)!=0)continue;
    if(editing==null&&OriginalOnly(dir)){
     var stamp=File.GetLastWriteTimeUtc(Path.Combine(dir,"complete.dpapi"));
     all.Add(new Item{Folder=dir,Timestamp=stamp.Ticks,Label="停止 "+stamp.ToLocalTime().ToString("yyyy/MM/dd HH:mm:ss")+"  "+id.Substring(0,8)+"　字幕から再作成（未照合）"});
    }
    foreach(string file in Revisions(dir)){
     string name=Path.GetFileNameWithoutExtension(file);
     DateTime stamp=File.GetLastWriteTimeUtc(file);
     all.Add(new Item{Folder=dir,Name=name,Timestamp=stamp.Ticks,Label=(editing!=null&&editing.BaseRevision==name?"【編集中の元の版】":"")+(name.StartsWith("spare-")?"【競合控え・未統合】":"")+"作成 "+Directory.GetCreationTime(dir).ToString("yyyy/MM/dd HH:mm:ss")+"  "+id.Substring(0,8)+"　保存 "+stamp.ToLocalTime().ToString("yyyy/MM/dd HH:mm:ss")+"  "+name.Substring(6,8)});
    }
   }
   foreach(var item in all.OrderByDescending(x=>x.Timestamp))choices.Items.Add(item);
   choices.SelectedIndex=-1;
   status.Text=all.Count==0?"保存した下書きはありません。":"開きたい版を選んでください。";
  }catch{choices.Items.Clear();status.Text="下書きの一覧を確認できません。保存先を確認してください。";}
 }
 async Task LoadDraft(){
  var item=choices.SelectedItem as Item;if(busy||item==null)return;
  ResetComparison();busy=true;choices.Enabled=false;open.Enabled=false;Review=null;
  status.Text="録音、字幕、下書きを照合中です。";
  var stop=new System.Threading.CancellationTokenSource();
  int groups=0;
  Action progress=()=>System.Threading.Interlocked.Increment(ref groups);
  var pulse=new Timer{Interval=300};
  pulse.Tick+=(s,e)=>{if(!stop.IsCancellationRequested)status.Text="照合中　"+System.Threading.Volatile.Read(ref groups)+"区間確認済み";};
  EventHandler abort=(s,e)=>{stop.Cancel();cancelRead.Enabled=false;status.Text="照合を中止しています。";};
  cancelRead.Click+=abort;cancelRead.Enabled=true;cancelRead.Visible=true;pulse.Start();
  try{
   var listed=choices.Items.Cast<Item>().Where(x=>x.Folder==item.Folder&&x.Name!=null).ToDictionary(x=>x.Name,x=>x.Timestamp,StringComparer.Ordinal);
   var draft=await Task.Run(()=>{
    VerifyList(item.Folder,listed);
    if(item.Name==null){
     string stopPath=Path.Combine(item.Folder,"complete.dpapi");
     if(!OriginalOnly(item.Folder)||File.GetLastWriteTimeUtc(stopPath).Ticks!=item.Timestamp)throw new IOException();
     var original=VisitDraft.OpenTracked(item.Folder,stop.Token,progress);
     if(!OriginalOnly(item.Folder)||File.GetLastWriteTimeUtc(stopPath).Ticks!=item.Timestamp)throw new IOException();
     VerifyList(item.Folder,listed);return original;
    }
    string path=Path.Combine(item.Folder,item.Name+".dpapi");
    if(File.GetLastWriteTimeUtc(path).Ticks!=item.Timestamp)throw new IOException();
    var result=VisitDraft.RestoreTracked(item.Folder,item.Name,stop.Token,progress);
    if(File.GetLastWriteTimeUtc(path).Ticks!=item.Timestamp)throw new IOException();
    VerifyList(item.Folder,listed);return result;
   });
   pulse.Stop();cancelRead.Visible=false;
   stop.Token.ThrowIfCancellationRequested();
   if(!Object.ReferenceEquals(choices.SelectedItem,item))return;
   if(editing!=null){

    diff.Text=editing.Differences(draft);
    status.Text="比較のみです。閉じると編集中の内容に戻ります。";
    if(draft.IsSpare&&!editing.IsSpare&&focusId>0&&!editing.At(focusId).CheckEnd&&
       !editing.Confirmed(focusId)&&editing.Note(focusId)==""&&draft.Note(focusId)!=""){
     checkedSpare=draft;
     diff.Text="対象 #"+focusId+" "+editing.At(focusId).Time+" "+editing.At(focusId).Text+Environment.NewLine+
      "控えのメモ　"+draft.Note(focusId)+Environment.NewLine+Environment.NewLine+diff.Text;
     take.Text="#"+focusId+" のメモだけを未確認で取り込む(&I)";
     take.Visible=true;take.Enabled=true;
     status.Text="5欄への反映と保存は、元の画面で確認してください。";
    }
    diff.Focus();return;
   }
   Review=new VisitReviewForm(draft);
   Review.Text=item.Name==null?"字幕から再作成　確認・訂正は未保存です":(draft.IsSpare?"競合控え　":"保存した下書き　")+item.Label;
   if(!draft.IsSpare&&draft.HasMultipleVersions)Review.Text="【複数の保存版あり・Alt+Bで比較】"+Review.Text;
   if(draft.HasDraftFragment)Review.Text="【保存途中の訂正は未反映】"+Review.Text;
   if(Visible){using(Review)Review.ShowDialog(this);Reload();}
  }catch(OperationCanceledException){
   if(!stop.IsCancellationRequested){status.Text="照合できませんでした。";return;}
   Review=null;ResetComparison();status.Text="照合を中止しました。保存内容は変わっていません。";
  }catch(ChangedList){
   Review=null;ResetComparison();Reload();
   if(choices.Items.Count>0)status.Text="この面談の保存版が変わりました。一覧を更新しました。日時と版を確認し、再度選択してください。";
  }catch{status.Text=item.Name==null?"字幕と録音を照合できません。一覧を開き直して保存済みの版をご確認ください。":"選択した版を照合できません。別の版には切り替えていません。";Review=null;}
  finally{pulse.Dispose();cancelRead.Click-=abort;cancelRead.Visible=false;stop.Dispose();busy=false;choices.Enabled=true;open.Enabled=choices.SelectedIndex>=0;}
 }
}





