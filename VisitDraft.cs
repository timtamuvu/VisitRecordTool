using System;
using System.IO;
using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using System.Security.Cryptography;
using System.Collections.Generic;

public sealed class VisitEvidence {
 const string HomePattern=@"(?:私|わたし|僕)は[、 　]?(?:これからも|今後も)?(?:自宅|家|今の家)で(?:暮らし|暮らし続け|生活し)たいです";
 const string NightPattern=@"(?<life>(?:夜中|夜間|明け方)にトイレに起きるのが(?<before>[一二三四五六七八九十0-9０-９]{1,2})回から(?<after>[一二三四五六七八九十0-9０-９]{1,2})回に(?<dir>増えました|減りました))";
 internal readonly bool NightConflict;
 static bool ConsistentNight(Match nightly){
  int before=NightNumber(nightly.Groups["before"].Value),after=NightNumber(nightly.Groups["after"].Value);
  return before>=0&&after>=0&&before!=after&&(before<after)==(nightly.Groups["dir"].Value=="増えました");
 }
 static int NightNumber(string value){
  string n=value.Normalize(NormalizationForm.FormKC);
  int number;
  if(int.TryParse(n,NumberStyles.None,CultureInfo.InvariantCulture,out number))
   return n==number.ToString(CultureInfo.InvariantCulture)?number:-1;
  const string digits="一二三四五六七八九";
  if(n=="十")return 10;
  if(n.Length==1)return digits.IndexOf(n[0])+1;
  if(n[0]=='十'&&digits.Contains(n[1].ToString()))return 11+digits.IndexOf(n[1]);
  if(n[1]=='十'&&digits.IndexOf(n[0])>=1)return 10*(digits.IndexOf(n[0])+1);
  return -1;
 }
 internal readonly string HomeWish;
 internal readonly bool FamilyConcern;
 public readonly int Id, StartByte, EndByte, SuggestedField;
 public readonly string UnsupportedTranscript;
 public readonly string Text, Reason, Time, Summary, TimeQuestion, TimeReply;
 public readonly bool CheckEnd,MissingText,CountUncertain,DigitalSilence;
 internal readonly string CountMemo,CountLabel;
 internal static string CountDigits(string value){
  const string chars="一二三四五六七";
  return Regex.Replace(value,@"(?<=週)[一二三四五六七](?=回)",m=>(chars.IndexOf(m.Value[0])+1).ToString(CultureInfo.InvariantCulture));
 }
 static bool Asked(VisitEvidence prior,int start){
  if(prior==null||prior.CheckEnd||start<prior.EndByte||start-prior.EndByte>160000)return false;
  var q=prior.Text.Split(new[]{'。'},StringSplitOptions.RemoveEmptyEntries);
  if(q.Length==0||Regex.IsMatch(prior.Text,"家族|代理|代わり|ではなく|訂正|未定|保留"))return false;
  return Regex.IsMatch(q[q.Length-1].Trim(),@"\A(?:サービスの曜日と回数について[ 、]*)?ご?本人の(?:ご?希望|意向)を(?:もう一度)?(?:お願いします|教えてください)\z");
 }
 internal VisitEvidence(int id,string[] parts,VisitEvidence previous=null){
  Id=id;StartByte=int.Parse(parts[0],CultureInfo.InvariantCulture);EndByte=int.Parse(parts[1],CultureInfo.InvariantCulture);
  CheckEnd=parts[2]=="CHECK_END";Text=parts[3];
  Time=TimeSpan.FromTicks(StartByte*TimeSpan.TicksPerSecond/32000).ToString(@"hh\:mm\:ss\.fff",CultureInfo.InvariantCulture);
  if(parts[2]=="ZERO_SPAN"){UnsupportedTranscript=Text;Text="";CheckEnd=true;DigitalSilence=true;Reason="字幕の時刻は無音です。時刻ずれや誤認識の可能性があります。反映保留。";return;}
  if(parts[2]=="ZERO_PCM"){DigitalSilence=true;MissingText=true;CheckEnd=true;Text="";Reason="無音・要確認。音声信号がないため字幕はありません。";return;}
  if(parts[2]=="NO_TEXT"){MissingText=true;CheckEnd=true;Text="";Reason="末尾に字幕なし。音声を聞き直してください。";return;}
  if(previous!=null&&StartByte>=previous.EndByte&&StartByte-previous.EndByte<=160000){
   const string clock=@"(?:午前|午後)?[0-9０-９一二三四五六七八九十]{1,3}時(?:半|[0-9０-９一二三四五六七八九十]{1,3}分)?";
   var question=Regex.Match(previous.Text,@"(?:\A|[。！？?!])\s*(?:訪問介護|訪問看護|通所|デイサービス)の(?:時間|開始時刻)は[ 、]*(?<time>"+clock+@")(?:でしたか|ですか)[？?。]?\z");
   var reply=Regex.Match(Text,@"\A(?:いえ|いいえ|違います|訂正します)[。、, ]+(?<time>"+clock+@")です(?:[。 ]|\z)");
   if(question.Success&&reply.Success){
    TimeQuestion=question.Groups["time"].Value;
    TimeReply=reply.Groups["time"].Value;
   }
  }
  if(CheckEnd){Reason="末尾を聞き直し";return;}
  if(VisitDraft.PossibleFallHomophone(Text)){Reason="「店頭」が「転倒」の聞き違いでないか、音声と発言者を確認";return;}
  if(Regex.IsMatch(Text,@"\A(?:長女|長男|次女|次男|娘|息子|家族|妻|夫)(?:としては[、 　]?|です[。 、　]+)(?:夜間|夜中|日中|外出時|入浴時)の転倒が心配です。?\z")){
   FamilyConcern=true;SuggestedField=4;Reason="家族の発言か確認。転倒への心配です。転倒の有無は別に確認";return;
  }
  var nightly=Regex.Match(Text,@"\A(?:(?<home>"+HomePattern+@")[。 　]+)?"+NightPattern+@"。?\z");
  if(nightly.Success){
   if(nightly.Groups["home"].Success)HomeWish=nightly.Groups["home"].Value;
   if(!ConsistentNight(nightly)){
    NightConflict=true;Reason="夜間の回数と増減を照合できません。聞き直して訂正してください。";return;
   }
   SuggestedField=2;Summary=nightly.Groups["life"].Value+"。";Reason="夜間の回数と変化を聞き直して確認";return;
  }
  var sentences=Text.Split(new[]{'。'},StringSplitOptions.RemoveEmptyEntries);
  if(sentences.Length>0&&sentences.Length<=4&&!Regex.IsMatch(Text,"訂正|ではなく|未定|未決|保留|検討|[？?]|かもしれ|決めて|違います|やっぱり|取り消")){
   string first=sentences[0].Trim(),last=sentences[sentences.Length-1].Trim();
   string normalized=CountDigits(first);
   var wish=VisitDraft.Answer.Match(normalized);
   bool safe=true;
   for(int i=1;i<sentences.Length;i++){
    string more=CountDigits(sentences[i].Trim());
    var denial=Regex.Match(more,@"\A週([1-7])回ではありません\z");
    if(denial.Success&&wish.Success&&denial.Groups[1].Value!=wish.Groups["old"].Value)continue;
    if(!Regex.IsMatch(more,@"\A(?:[月火水木金土日]曜日(?:と[月火水木金土日]曜日)*です|[月火水木金土日]曜日にも行ってくれると安心です)\z"))safe=false;
   }
   if(safe&&(sentences.Length>1||normalized!=first)){
    if(wish.Success&&Asked(previous,StartByte)){
     SuggestedField=3;Summary=first+"。";Reason="本人への質問の後です。話者・希望回数・否定を原文で確認";return;
    }
    if(Regex.IsMatch(normalized,@"\A(?:長女|長男|娘|息子|妻|夫)の私は(?:デイサービス|通所|訪問介護)を週[1-7]回に(?:増やして|減らして|して)ほしいです\z")){
     SuggestedField=4;Summary=first+"。";Reason="家族の希望と決定事項を区別して確認";return;
    }
   }
   if(sentences.Length>1&&!Regex.IsMatch(Text,"ません|ない|代理|代わり|欠席|不在|不満")){
    if(Regex.IsMatch(last,@"\A(?:本日は|今日は)[、 ]*ご?本人と(?:長女|長男|娘|息子|妻|夫|ご家族)(?:さん|様)?(?:に|から)お話を(?:伺います|うかがいます|伺いました)\z")){
     SuggestedField=1;Summary=last+"。";Reason="実際に同席した人を確認";return;
    }
    var tailNight=Regex.Match(last,@"\A"+NightPattern+@"\z");
    if(tailNight.Success){
     if(!ConsistentNight(tailNight)){NightConflict=true;Reason="夜間の回数と増減を照合できません。聞き直して訂正してください。";return;}
     if(sentences.Length==2&&Regex.IsMatch(first,@"\A"+HomePattern+@"\z"))HomeWish=first;
     SuggestedField=2;Summary=last+"。";Reason="夜間の回数と変化を聞き直して確認";return;
    }
    if(Regex.IsMatch(last,@"\A(?:今の|現在の)?(?:配食サービス|訪問介護|訪問看護|デイサービス|通所)(?:に|には|は)(?:とても)?満足しています\z")){
     SuggestedField=5;Summary=last+"。";Reason="満足度の対象と話者を確認。他の文は反映しません";return;
    }
   }
  }
  if(Regex.IsMatch(Text,@"\A(?:本日は|今日は)[、 ]*ご?本人と(?:長女|長男|娘|息子|妻|夫|ご家族)(?:さん|様)?(?:に|から)お話を(?:伺います|うかがいます|伺いました)。?\z")){
   SuggestedField=1;Reason="呼びかけだけでは同席は不明です。実際の面談者を確認";return;
  }
  var change=Regex.Match(Text,@"\A(?:(?<home>"+HomePattern+@")[。 　]+)?(?<when>夜中|夜間|明け方)にトイレに起きるのが(?<before>[0-9０-９]{1,2})(?:階|回)から(?<after>[0-9０-９]{1,2})(?:階|回)に(?<dir>増えました|減りました)。?\z");
  if(change.Success&&Text.Contains("階")){
   CountUncertain=true;
   if(change.Groups["home"].Success)HomeWish=change.Groups["home"].Value;
   if(!ConsistentNight(change)){
    NightConflict=true;Reason="回と階の聞き違いに加え、回数と増減を照合できません。聞き直して訂正してください。";return;
   }
   SuggestedField=2;
   string before=change.Groups["before"].Value.Normalize(NormalizationForm.FormKC);
   string after=change.Groups["after"].Value.Normalize(NormalizationForm.FormKC);
   string subject=change.Groups["when"].Value+"にトイレに起きる回数が";
   string direction=change.Groups["dir"].Value+"。";
   Summary=subject+direction;
   CountLabel=before+"回→"+after+"回";
   CountMemo=subject+before+"回から"+after+"回に"+direction;
   Reason="回数と階数の聞き違いを確認。数値は反映しません";return;
  }
  if(Regex.IsMatch(Text,@"[0-9０-９]+階")&&Regex.IsMatch(Text,"トイレ|服薬|起きる|回数")&&
     !Regex.IsMatch(Text,@"\A(?:トイレ|お手洗い|便所)(?:の場所)?は[、 　]*(?:[0-9０-９]{1,2}階(?:です|にあります)|[0-9０-９]{1,2}階から[0-9０-９]{1,2}階に(?:移りました|移動しました|移設されました))。?\z")){
   CountUncertain=true;Reason="回数と階数の聞き違いを確認";return;
  }
  if(previous!=null&&!previous.CheckEnd&&StartByte>=previous.EndByte&&StartByte-previous.EndByte<=160000&&
     Regex.IsMatch(previous.Text,@"\A(?:サービスの曜日と回数について[ 、]*)?ご?本人の(?:ご?希望|意向)を(?:もう一度)?(?:お願いします|教えてください)。?\z")&&
     VisitDraft.Answer.IsMatch(Text)){
   SuggestedField=3;Reason="本人への質問の直後です。回答した人を確認";return;
  }
  if(Regex.IsMatch(Text,@"\A(?:長女|長男|娘|息子|妻|夫)の私は(?:デイサービス|通所|訪問介護)を週[1-7]回に(?:増やして|減らして|して)ほしいです。?\z")){
   SuggestedField=4;Reason="家族の希望です。話者と回数を確認";return;
  }
  if(Regex.IsMatch(Text,@"\A(?:今の|現在の)?(?:配食サービス|訪問介護|訪問看護)(?:に|には|は)(?:とても)?満足しています。?\z")){
   SuggestedField=5;Reason="対象のサービスと発言者を確認";return;
  }
  if(VisitDraft.Change.IsMatch(Text)){Reason="訂正・本人と旧希望を確認";SuggestedField=3;return;}
  if(Regex.IsMatch(Text,"訂正|ではな|未定|未決|保留|検討|[？?]|ません|わから|分から|かもしれ|ない|違いま|決めて")){Reason="否定・訂正・未決定などを確認";return;}
  if(Regex.IsMatch(Text,@"\A(?:本日は|今日は)?[^。]{1,50}(?:同席|面談を実施|と面談)(?:です|しました|しています|されました)?。?\z"))SuggestedField=1;
  else if(Regex.IsMatch(Text,@"\A[^。]{0,50}(?:生活|歩行|食事|睡眠|外出|入浴)[^。]{0,35}(?:変化なし|変わりなし|増えました|減りました|になりました)。?\z"))SuggestedField=2;
  else if(VisitDraft.Prior.IsMatch(Text))SuggestedField=3;
  else if(Regex.IsMatch(Text,@"\A(?:家族|娘|息子|長女|長男|妻|夫)としては?(?:通所|デイサービス|訪問介護)を週[1-7]回希望します。?\z"))SuggestedField=4;
  else if(Regex.IsMatch(Text,@"\A(?:今の|現在の)?(?:サービス|通所|デイサービス|訪問介護)(?:に|には|は)(?:とても)?満足しています。?\z"))SuggestedField=5;
  if(SuggestedField==0){
   string caution=VisitDraft.ContextCheck(Text);
   if(caution!=null){Reason=caution;return;}
  }
  Reason=SuggestedField==0?"内容と話者を確認":SuggestedField==3||SuggestedField==4?"話者と希望を確認":"内容を確認";
 }
}
public sealed partial class VisitDraft {
 readonly List<string[]> audioIndex=new List<string[]>();
 internal static readonly Regex Answer=new Regex(@"\A私は(?<item>デイサービス|通所|訪問介護)(?:は|を)週(?<old>[1-7])回(?:がいいです|にしたいです)。?\z");
 internal static readonly Regex Prior=new Regex(@"\A私は(?<item>通所|訪問介護|デイサービス)を週(?<old>[1-7])回希望します。?\z");
 internal static readonly Regex Change=new Regex(@"\A訂正します[。、]私の(?<item>通所|訪問介護|デイサービス)希望は週(?<old>[1-7])回ではなく週(?<now>[1-7])回です。?\z");
 static readonly string[] Names={"面談者","生活状況等の変化","本人の主訴・意向","家族の主訴・意向","サービス提供に関する満足度"};
 readonly List<VisitEvidence> items=new List<VisitEvidence>();
 readonly HashSet<int> home=new HashSet<int>();
 internal bool HomeConfirmed(int id){return home.Contains(id);}
 internal bool HomePending(int id){return At(id).HomeWish!=null&&!home.Contains(id)&&AppliedField(id)!=3;}
 internal void ToggleHome(int id){
  if(!validatingStored&&LegacySilent(id)&&!home.Contains(id))throw new InvalidOperationException("NO_SIGNAL");
  if(At(id).HomeWish==null||AppliedField(id)==3)throw new InvalidOperationException("HOME");
  if(!home.Remove(id))home.Add(id);
 }
 readonly HashSet<int> accepted=new HashSet<int>();
 readonly Dictionary<int,string> notes=new Dictionary<int,string>();
 readonly Dictionary<int,int> edits=new Dictionary<int,int>();
 public int AppliedField(int id){int field;return edits.TryGetValue(id,out field)?field:0;}
 public void ApplyNote(int id,int field,string reviewed){
  if(!validatingStored&&LegacySilent(id))throw new InvalidOperationException("NO_SIGNAL");
  var item=At(id);
  if(field<1||field>5||item.CheckEnd||Confirmed(id)||String.IsNullOrWhiteSpace(reviewed)||Note(id)!=reviewed)
   throw new InvalidOperationException("CHECK_NOTE");
  if(CorrectionHold(id,field)!=null)throw new InvalidOperationException("PRIOR_REQUIRED");
  if(field==3&&HomeConfirmed(id))throw new InvalidOperationException("HOME");
  edits.Add(id,field);
 }
 public string Note(int id){string value;return notes.TryGetValue(id,out value)?value:"";}
 public void Annotate(int id,string value){
  if(id<1||id>Count||value==null||value.Length>1500||value.IndexOfAny(new[]{'\r','\n','\0'})>=0)throw new ArgumentException();
  if(Note(id)==value)return;
  if(Confirmed(id)||ReviewedOnly(id))Undo(id);
  if(String.IsNullOrWhiteSpace(value))notes.Remove(id);else notes[id]=value;
 }
 public static string Title(int field){return Names[field-1];}
 internal string BaseRevision{get;private set;}
 internal string CurrentFolder{get{return folder;}}
 string ReviewState(int i){
  if(ReviewedOnly(i))return "確認済み・5欄に反映なし";
  int field=AppliedField(i);
  return (HomeConfirmed(i)?"自宅希望確認済み・":"")+(field>0?"訂正を反映 "+Title(field):Confirmed(i)?"原文を確認済み":"未確認")+
   (Note(i).Length==0?"":"　メモ "+Note(i));
 }
 internal string Differences(VisitDraft saved){
  if(folder!=saved.folder||hashes.ToString()!=saved.hashes.ToString()||Count!=saved.Count)throw new InvalidDataException("SOURCE");
  var result=new StringBuilder();
  for(int i=1;i<=Count;i++){
   string current=ReviewState(i),other=saved.ReviewState(i);
   if(current==other)continue;
   result.AppendLine("#"+i+" "+At(i).Time+" "+At(i).Text);
   result.AppendLine("編集中　"+current).AppendLine("保存版　"+other).AppendLine();
  }
  return result.Length==0?"確認状態と訂正メモに差はありません。":result.ToString();
 }
 public sealed class RevisionConflict : IOException {}
 string revisions;
 readonly string folder;
 readonly StringBuilder hashes=new StringBuilder();
 VisitDraft(string path){folder=Path.GetFullPath(path);}
 internal bool HasDraftFragment{get;private set;}
 public static VisitDraft Open(string folder){return OpenTracked(folder,System.Threading.CancellationToken.None,null);}
 internal static VisitDraft OpenTracked(string folder,System.Threading.CancellationToken cancel,Action progress){
  var draft=new VisitDraft(folder);
  draft.revisions=new VisitStore(draft.folder).DraftSnapshot();
  var verified=VisitSession.VerifyForReview(draft.folder,text=>{draft.AddStage(text);if(progress!=null)progress();},row=>draft.legacySilent.Add(draft.items.Count+row+1),cancel);
  cancel.ThrowIfCancellationRequested();
  draft.HasDraftFragment=verified.HasDraftFragment;
  draft.AtRecordingLimit=verified.TotalBytes>=VisitSession.StopBytes;
  if(!verified.DraftReady||draft.items.Count==0)throw new InvalidDataException("NOT_READY");
  draft.HasSpare=Directory.GetFiles(draft.folder,"spare-*.dpapi").Length>0;
  draft.IndexComparisons();
  return draft;
 }
 readonly HashSet<int> legacySilent=new HashSet<int>();
 readonly HashSet<int> unsupportedContext=new HashSet<int>();
 internal bool ContextHold(int id){return unsupportedContext.Contains(id);}
 internal bool LegacySilent(int id){return legacySilent.Contains(id);}
 internal int LegacySilentCount{get{return legacySilent.Count;}}
 internal bool LegacySignalCheck{get;private set;}
 void AddStage(string stage){
  if(stage.StartsWith("V2|",StringComparison.Ordinal))LegacySignalCheck=true;
  audioIndex.Add(stage.Substring(0,stage.IndexOf((char)10)).Split('|'));
  AppendStageHash(hashes,stage);
  string[] rows=stage.Split('\n');
  for(int j=1;j<rows.Length-1;j++){
   if(items.Count>=50000)throw new InvalidDataException("ROW_LIMIT");
   var parts=rows[j].Split('\t');
   var row=new VisitEvidence(items.Count+1,parts,items.Count==0?null:items[items.Count-1]);
   if(LegacySilent(items.Count)&&!LegacySilent(row.Id)){
    var alone=new VisitEvidence(row.Id,parts);
    if(row.SuggestedField!=alone.SuggestedField||row.Summary!=alone.Summary||row.TimeReply!=alone.TimeReply)
     unsupportedContext.Add(row.Id);
   }
   items.Add(row);
  }
 }
 public int SilentGroups{get{return items.FindAll(row=>row.DigitalSilence).Count;}}
 public bool MissingTail{get{return Count>0&&At(Count).MissingText;}}
 public bool AtRecordingLimit{get;private set;}
 public int Count{get{return items.Count;}}
 public VisitEvidence At(int id){return items[id-1];}
 readonly HashSet<int> reviewedOnly=new HashSet<int>();
 public bool ReviewedOnly(int id){return reviewedOnly.Contains(id);}
 public int ReopenedForReview{get;private set;}
 internal int ReopenedNight{get;private set;}
 internal int ReopenedCorrections{get;private set;}
 bool validatingStored;
 internal static bool PossibleFallHomophone(string text){
  return Regex.IsMatch(text,@"(?:夜間|夜中|深夜|起き上がり時|移乗時|入浴時)[のに]\s*店頭(?:が|のことが)\s*(?:心配|不安)") &&
   !Regex.IsMatch(text,@"店舗|売り場|営業時間|陳列|販売|接客|閉店|開店|店頭受取|店頭受け取り");
 }
 internal static string ContextCheck(string text){
  if(PossibleFallHomophone(text))return "転倒の聞き違いでないか聞き直し";
  if(WithdrawalMention(text))return "撤回・取消の有無と対象、発言者を確認";
  if(Regex.IsMatch(text,"つま[ずづ]|躓|転ん|ころん|転び|転ぶ|ふらつ|よろけ|滑っ|すべっ|尻もち|尻餅"))
   return "つまずきと転倒の有無を前後の発言で確認";
  if(Regex.IsMatch(text,@"(?:自分|じぶん)\s*で[^。！？!?]{0,24}(?:やりたい|したい|やってみたい|してみたい|試したい)|準備\s*だけ[^。！？!?]{0,20}(?:助かり|助かる|いいです|ほしい|欲しい)"))
   return "誰の意向か、自分で行いたいことと支援を望む範囲を確認";
  if(Regex.IsMatch(text,@"(?:以前|前|これまで)\s*より[^。！？!?]{0,28}時間\s*が\s*(?:かかる|掛かる)\s*ように\s*な(?:った|りま)"))
   return "以前より時間がかかる動作と、変化した時期を確認";
  if(Regex.IsMatch(text,"続けたい|つづけたい|暮らしたい|過ごしたい|住みたい|帰りたい|戻りたい|にいたい|でいたい|行きたい|通いたい|受けたい|変えたい|増やしたい|減らしたい"))
   return "誰の意向かを原文で確認";
  if(Regex.IsMatch(text,"[月火水木金土日]曜|平日|週末|土日|隔週"))
   return ScheduleReason;

  return null;
 }
 internal bool SplitFrequency(int id){
  if(id<2||id>Count)return false;
  var before=At(id-1);var after=At(id);
  if(before.CheckEnd||after.CheckEnd||after.StartByte<before.EndByte||after.StartByte-before.EndByte>160000)return false;
  const string count=@"週\s*(?:に|あたり|当たり)?\s*[0-9０-９一二三四五六七八九十]+\s*(?:回|度|日)";
  return Regex.IsMatch(before.Text,count+@"\s*(?:ではなくて?|じゃなくて?|でなくて?)[、。,.，\s]*\z")&&
    Regex.IsMatch(after.Text,@"\A\s*"+count+@"(?:です|に|を|が|で|希望|と|だ|の|[、。,.，\s]|\z)");
 }
 internal bool SplitMember(int id){return SplitFrequency(id)||SplitFrequency(id+1);}
 internal static bool FrequencyDenial(string text){
  return Regex.IsMatch(text,@"\A(?:いいえ[、。 　]+|いえ[、。 　]+)?週\s*(?:に|あたり|当たり)?\s*[0-9０-９一二三四五六七八九十]+\s*(?:回|度|日)(?:ではありません|じゃありません|ではないです|じゃないです|ではない|じゃない)。?\z");
 }
 internal static bool FrequencyRevision(string text){
  return Regex.IsMatch(text,"訂正|ではなく|じゃなく|でなく|ではありません。週|言い直")&&
   Regex.IsMatch(text,@"週\s*(?:に|あたり|当たり)?\s*[0-9０-９一二三四五六七八九十]+\s*(?:回|度|日)");
 }
 internal static bool WithdrawalMention(string text){
  return Regex.IsMatch(text,@"撤回|取り?消[さしすせそ]|取り?け[さしすせそ]|キャンセル|白紙\s*に\s*(?:戻|もど)|(?:さっき|先ほど|今)の(?:話|希望|件)(?:は|を)\s*(?:なし|無し|なかったこと)");
 }
 internal static bool DecisionPending(string text){
  return Regex.IsMatch(text,@"未定|未決|保留|決(?:まっ|め)て\s*(?:い)?(?:ません|ない|おりません)|決定して\s*(?:い)?(?:ません|ない|おりません)|結論(?:が|は)まだ");
 }
 internal static bool NeedsAttention(string text){
  return CoreAttention(text)||WithdrawalMention(text)||DecisionPending(text)||ContextCheck(text)!=null||FrequencyRevision(text);
 }
 const string ScheduleReason="曜日・頻度の話者と、希望か決定かを確認";
 internal static bool ScheduleOnly(string text){
  return !CoreAttention(text)&&!FrequencyRevision(text)&&ContextCheck(text)==ScheduleReason;
 }
 static bool CoreAttention(string text){
  return Regex.IsMatch(text,@"ではな|ません|ない|未定|未決|保留|検討|わから|分から|かもしれ|違いま|決めて|未確認|不明|未聴取|聞き取れ|希望|したい|ほしい|欲しい|がいい|が良い|断り|拒否|中止|延期|見送り|やめ|困っ|転倒|服薬|痛み|[?？]|[0-9０-９一二三四五六七八九十]+(?:回|日|時|分|錠|割)");
 }
 public bool CanReviewOnly(int id){
  return !ContextHold(id)&&!LegacySilent(id)&&!SplitMember(id)&&LegacyEligible(id)&&!At(id).CountUncertain&&!NeedsAttention(At(id).Text);
 }
 bool LegacyEligible(int id){
  var row=At(id);
  return !Confirmed(id)&&!ReviewedOnly(id)&&Note(id)==""&&(row.SuggestedField==0||(validatingStored&&row.FamilyConcern))&&
   !row.CheckEnd&&!row.MissingText&&row.TimeReply==null&&(id==Count||At(id+1).TimeReply==null)&&
   !Regex.IsMatch(row.Text,"訂正|ではなく|言い直|間違|取り消");
 }
 public void ReviewOnly(int id){
  if(!CanReviewOnly(id))throw new InvalidOperationException("CHECK_REQUIRED");
  reviewedOnly.Add(id);
 }
 internal bool OtherFieldEdit(int id){
  int field=AppliedField(id);
  return At(id).SuggestedField==2&&field!=0&&field!=2;
 }
 internal bool LifeAlert(int id){return (At(id).NightConflict&&AppliedField(id)>0&&AppliedField(id)!=2)||(At(id).HomeWish!=null&&!At(id).CountUncertain&&OtherFieldEdit(id));}
 internal bool CountAlert(int id){return At(id).CountUncertain&&(AppliedField(id)==0||OtherFieldEdit(id));}
 string[] CurrentFields(){
  var values=new string[5];
  for(int i=0;i<values.Length;i++)values[i]=Field(i+1);
  return values;
 }
 internal string PendingNotice(){return PendingNotice(CurrentFields());}
 string PendingNotice(string[] values){
  var empty=new List<string>();
  for(int i=0;i<values.Length;i++)if(values[i].Length==0)empty.Add(Names[i]);
  string coverage="下書きに反映 "+(5-empty.Count)+"/5欄";
  if(empty.Count>0)coverage+="　空欄："+String.Join("、",empty);
  int extra=0;
  foreach(int id in accepted)if(CountAlert(id))extra++;
  int life=0;
  foreach(int id in edits.Keys){
   if(CountAlert(id))extra++;
   if(LifeAlert(id))life++;
  }
  int wishes=0;
  foreach(var row in items)if(HomePending(row.Id))wishes++;
  int recheck=0;
  foreach(int id in legacySilent)if(Confirmed(id)||ReviewedOnly(id))recheck++;
  foreach(int id in unsupportedContext)if(Confirmed(id)||ReviewedOnly(id))recheck++;
  bool withdrawal=AppendWithdrawalReview(null,3,values[2])||AppendWithdrawalReview(null,4,values[3]);
  bool remaining=Pending==0&&(withdrawal||extra>0||life>0||wishes>0||recheck>0);
  return (remaining?"確認が残っています":Pending==0?"未確認の発言なし": "要確認 "+Pending+"件")+(extra==0?"":(remaining?"　回数要確認 ":"　ほかに回数要確認 ")+extra+"件")+(life>0?"　生活変化要確認 "+life+"件":"")+(wishes>0?"　自宅希望の話者要確認 "+wishes+"件":"")+(recheck>0?"　旧字幕の再確認 "+recheck+"件":"")+(withdrawal?"　撤回・取消と先行記録を照合":"")+"\n"+coverage;
 }
 public int Pending{get{return Count-accepted.Count-edits.Count-reviewedOnly.Count;}}
 public bool Confirmed(int id){return accepted.Contains(id)||edits.ContainsKey(id);}
 public void Confirm(int id,int field){
  if(!validatingStored&&ContextHold(id))throw new InvalidOperationException("NO_CONTEXT");
  if(!validatingStored&&LegacySilent(id))throw new InvalidOperationException("NO_SIGNAL");
  var item=At(id);
  if(validatingStored&&item.NightConflict&&field==0&&!item.CheckEnd){accepted.Add(id);return;}
  if(notes.ContainsKey(id)||field<1||item.SuggestedField!=field||item.CheckEnd)throw new InvalidOperationException("CHECK_REQUIRED");
  if(CorrectionHold(id,field)!=null)throw new InvalidOperationException("PRIOR_REQUIRED");
  accepted.Add(id);
 }
 readonly Dictionary<int,int> comparisons=new Dictionary<int,int>();
 void IndexComparisons(){
  foreach(var row in items){
   if(row.CheckEnd||row.SuggestedField!=3||!Change.IsMatch(row.Text))continue;
   int prior=FindPrior(row.Id);
   if(prior==0||comparisons.ContainsKey(prior))continue;
   comparisons.Add(prior,row.Id);
   comparisons.Add(row.Id,prior);
  }
 }
 internal int ComparisonFor(int id){
  int other;
  return comparisons.TryGetValue(id,out other)?other:0;
 }
 internal string CorrectionHold(int id,int field){
  if(!Change.IsMatch(At(id).Text))return null;
  int prior=FindPrior(id);
  if(prior==0)return "元の希望を特定できません。訂正メモを残し、反映は保留してください。";
  if(!validatingStored&&(LegacySilent(prior)||ContextHold(prior)))return "元の希望 #"+prior+" は音声の根拠が不十分です。訂正は保留してください。";
  if(!accepted.Contains(prior)){
   if(Note(prior)!="")return "元の希望 #"+prior+" にメモがあります。内容を照合し、訂正は保留してください。";
   return "先に元の希望 #"+prior+" を確認してください（Alt+J）。";
  }
  return field==3?null:"この訂正の反映先は本人の主訴・意向です。";
 }
 static bool FirstPersonFrequency(VisitEvidence line){
  return Regex.IsMatch(line.Text,@"(?:^|[。！？])\s*(?:私|わたし|僕|ぼく)\s*(?:は|の|としては)\s*[^。！？]*週\s*(?:間\s*)?(?:に|で|あたり|当たり|につき)?\s*[一二三四五六七八九十0-9０-９]+\s*(?:回|度|日)|(?:^|。)\s*(?:私は|私の|わたしは|わたしの)[^。]*週\s*[一二三四五六七八九十0-9０-９]+\s*回");
 }
 internal IEnumerable<int> FrequencyReferences(int id){
  var change=Change.Match(At(id).Text);
  if(!change.Success||ComparisonFor(id)!=0)yield break;
  string item=change.Groups["item"].Value;
  for(int k=1;k<id;k++){
   var row=At(k);
   if(row.Text.Contains(item)&&(FirstPersonFrequency(row)||Change.IsMatch(row.Text)))yield return k;
  }
 }
 int FindPrior(int id){
  var m=Change.Match(At(id).Text);int found=0;
  if(!m.Success||m.Groups["old"].Value==m.Groups["now"].Value)return 0;
  for(int i=id-1;i>0;i--){
   var line=At(i);var prior=Prior.Match(line.Text);
   if(!prior.Success)prior=Answer.Match(line.Text);
   if(!prior.Success&&line.SuggestedField==3&&line.Summary!=null)prior=Answer.Match(VisitEvidence.CountDigits(line.Summary));
   // An unparsed first-person frequency is a veto, never a new source of attribution.
   if(!validatingStored&&!prior.Success&&line.Text.Contains(m.Groups["item"].Value)&&
      FirstPersonFrequency(line))return 0;
   if(prior.Success&&prior.Groups["item"].Value==m.Groups["item"].Value){
    if(line.SuggestedField!=3||found!=0||prior.Groups["old"].Value!=m.Groups["old"].Value)return 0;
    found=i;
   }else if(line.Text.Contains("訂正")||line.Text.Contains("ではなく"))return 0;
  }
  return found;
 }
 public void Undo(int id){
  reviewedOnly.Remove(id);accepted.Remove(id);edits.Remove(id);
  for(int n=id+1;n<=Count;n++)if(Confirmed(n)&&FindPrior(n)==id){accepted.Remove(n);edits.Remove(n);}
 }
 public string Field(int field){return RenderField(field,true);}
 internal string CopyFieldText(int field){return RenderField(field,false).TrimEnd('\n').Replace("\n","\r\n");}
 internal string CopyRecordText(){
  var fields=new List<string>();
  for(int i=1;i<=5;i++){
   var body=CopyFieldText(i);
   if(!String.IsNullOrWhiteSpace(body))fields.Add("【"+Title(i)+"】\r\n"+body);
  }
  return String.Join("\r\n\r\n",fields.ToArray());
 }
 string RenderField(int field,bool provenance){
  if(field<1||field>5)throw new ArgumentOutOfRangeException();
  var replaced=new HashSet<int>();var result=new StringBuilder();
  foreach(int id in accepted)if(Change.IsMatch(At(id).Text))replaced.Add(FindPrior(id));
  foreach(int id in edits.Keys)if(Change.IsMatch(At(id).Text))replaced.Add(FindPrior(id));
  foreach(var item in items){
   string prefix=provenance?"#"+item.Id+" "+item.Time+" ":"";
   if(field==3&&HomeConfirmed(item.Id))result.Append(prefix+item.HomeWish+"。\n");
   int target=AppliedField(item.Id);
   if(target>0){
    if(target==field&&!replaced.Contains(item.Id))result.Append(prefix+(provenance?"【職員訂正】":"")+Note(item.Id)+"\n");
    continue;
   }
   if(item.SuggestedField!=field||!Confirmed(item.Id)||replaced.Contains(item.Id))continue;
   var m=Change.Match(item.Text);
   string body=item.Summary??(m.Success?m.Groups["item"].Value+"を週"+m.Groups["now"].Value+"回希望。":item.Text);
   result.Append(prefix+body+"\n");
  }
  return result.ToString();
 }
 bool CloseRows(int id){
  if(id<2||id>Count)return false;
  var a=At(id-1);var b=At(id);
  return !a.CheckEnd&&!b.CheckEnd&&b.StartByte>=a.EndByte&&b.StartByte-a.EndByte<=160000;
 }
 void AppendFallContext(StringBuilder sb,VisitEvidence answer){
  int id=answer.Id;
  if(!CloseRows(id)||!Regex.IsMatch(answer.Text,@"\A(?:(?:いや|いえ|いいえ)[ 、。　]+)?(?:転んで|ころんで|転倒して)は?(?:いません|いないです|ません)。?\z"))return;
  var question=At(id-1);
  if(!Regex.IsMatch(question.Text,@"\A(?:その時は?|そのときは?)?[ 、　]*(?:転んでしまったの|転んだの|転倒したの|転倒しました|転びました)(?:です)?か[？?。]?\z"))return;
  int first=CloseRows(id-1)&&Regex.IsMatch(At(id-2).Text,"つま[ずづ]|躓")?id-2:id-1;
  int last=CloseRows(id+1)&&Regex.IsMatch(At(id+1).Text,"怪我|けが|ケガ")?id+1:id;
  bool pending=false;
  for(int i=first;i<=last;i++)if(!Confirmed(i)&&!ReviewedOnly(i))pending=true;
  if(!pending)return;
  sb.Append("転倒の有無は話者と前後の発言を確認してください。\n");
  for(int i=first;i<=last;i++){
   var row=At(i);
   string label=i==id?"転倒の否定・要照合":i==id-1?"転倒の質問":i<id?"つまずきの前後":"けがに関する発言";
   sb.Append("【"+label+"】#"+i+" "+row.Time+"　"+row.Text+"\n");
  }
 }
 // A withdrawal mention is not proof of which earlier statement was withdrawn.
 // Only link rows still displayed in the chosen field, including manual edits.
 bool AppendWithdrawalReview(StringBuilder output,int field,string saved){
  if(field!=3&&field!=4)return false;
  var matches=Regex.Matches(saved,@"(?m)^#([0-9]+) ");
  int last=-1;
  for(int i=matches.Count-1;i>0;i--){
   int id=int.Parse(matches[i].Groups[1].Value,CultureInfo.InvariantCulture);
   if(AppliedField(id)==field&&(WithdrawalMention(At(id).Text)||WithdrawalMention(Note(id)))){
    last=i;break;
   }
  }
  if(last<1)return false;
  if(output==null)return true;
  int change=int.Parse(matches[last].Groups[1].Value,CultureInfo.InvariantCulture);
  output.Append("【撤回・取消の対象を照合】#"+change+" "+At(change).Time+"　"+Title(field)+"に以前の記録も残っています。\n");
  output.Append("対象が一致するときだけ先行記録の確認を戻してください。自宅希望は「自宅希望の確認を戻す」を使います。\n");
  for(int i=0;i<last;i++){
   int start=matches[i].Index;
   output.Append("【同じ欄の先行記録】"+saved.Substring(start,matches[i+1].Index-start));
  }
  return true;
 }
 public string Preview(){return Preview(false);}
 internal string Preview(bool showCandidates){
  var values=CurrentFields();
  var sb=new StringBuilder(PendingNotice(values)+"\n");
  AppendWithdrawalReview(sb,3,values[2]);AppendWithdrawalReview(sb,4,values[3]);
  foreach(var e in items){
   if(ContextHold(e.Id)){
    sb.Append("【要確認】#"+e.Id+" "+e.Time+"　直前の質問が無音です。話者と内容を確認してください。\n");continue;
   }
   if(LegacySilent(e.Id)){
    sb.Append("【旧字幕・無音を再確認】#"+e.Id+" "+e.Time+"　別の記録と照合してください。\n");continue;
   }
   if(HomePending(e.Id))sb.Append("【本人意向・話者要確認】#"+e.Id+" "+e.Time+"　"+e.HomeWish+"（生活変化とは別に確認）\n");
   if(e.NightConflict&&AppliedField(e.Id)!=2)sb.Append("【回数と増減を再確認】#"+e.Id+" "+e.Time+(e.CountUncertain?"　回・階の聞き違いも含め、原文を聞き直してください。\n":"　原文を聞き直してください。\n"));
   else if(LifeAlert(e.Id))sb.Append("【生活変化要確認】#"+e.Id+" "+e.Time+"　別の欄に訂正を反映済みです。夜間の生活変化は未反映です。\n");
   if(CountAlert(e.Id)&&!e.NightConflict)sb.Append("【回数要確認】#"+e.Id+" "+e.Time+"　回・階の聞き違いの可能性。数値は未反映です。音声を確認してください。\n");
   AppendFallContext(sb,e);
   if(e.TimeReply!=null){
    var before=At(e.Id-1);
    sb.Append("【時刻の質問】#"+before.Id+" "+before.Time+" "+before.Text+"\n");
    sb.Append("【訂正候補・要確認】#"+e.Id+" "+e.Time+" "+e.Text+"　予定の確定は別途確認してください。\n");
   }
   if(SplitFrequency(e.Id)&&(!Confirmed(e.Id-1)||!Confirmed(e.Id))){
    var first=At(e.Id-1);
    sb.Append("【頻度の言い直し・話者要確認】#"+first.Id+" "+first.Time+"　"+first.Text+"\n【言い直しの後半】#"+e.Id+" "+e.Time+"　"+e.Text+"\n同じ人・同じサービスの発言か確認してください。自動で置き換えていません。\n");
   }
   if(Confirmed(e.Id)||ReviewedOnly(e.Id))continue;
   if(WithdrawalMention(e.Text)){
    sb.Append("【撤回・取消の有無を確認】#"+e.Id+" "+e.Time+"　"+e.Text+"\n発言者と対象、否定や質問かを確認してください。先の希望は自動で変更していません。\n");
   }
   if(FrequencyDenial(e.Text)){
    sb.Append("【頻度の否定・話者要確認】#"+e.Id+" "+e.Time+"　"+e.Text+"\n誰のどの希望についての発言か確認してください。\n");
   }
   if(!Change.IsMatch(e.Text)&&!SplitMember(e.Id)&&FrequencyRevision(e.Text)){
    sb.Append("【頻度の訂正候補】#"+e.Id+" "+e.Time+"　"+e.Text+"\n話者と変更前後の回数を確認してください。確認済みの欄には未反映です。\n");
   }
   if(Change.IsMatch(e.Text)){
    sb.Append("訂正を未確認 #"+e.Id+" "+e.Time+"　元の希望は更新前です。\n");
   }else if(DecisionPending(e.Text)){
    sb.Append("未決定の可能性 #"+e.Id+" "+e.Time+"　希望と決定を区別してください。\n");
   }
  }
  for(int f=1;f<=5;f++){
   string saved=values[f-1];
   sb.Append(Names[f-1]+"\n");
   if(!showCandidates){sb.Append(saved);continue;}
   if(saved.Length>0)sb.Append("【確認済】"+saved.TrimEnd('\n').Replace("\n","\n【確認済】")+"\n");
   bool found=false;
   foreach(var item in items){
    if(ContextHold(item.Id)||LegacySilent(item.Id)||item.SuggestedField!=f||Confirmed(item.Id))continue;
    found=true;
    string label=Note(item.Id)!=""?"訂正メモあり":Change.IsMatch(item.Text)?"訂正を確認":item.Summary!=null&&item.CountUncertain?"数値を要確認":item.Summary!=null?"未確認の抜粋":"未確認";
    string body=Note(item.Id)!=""?"原文とメモを確認してください":item.Summary??item.Text;
    sb.Append("【"+label+"】#"+item.Id+" "+item.Time+" "+body+"\n");
   }
   if(!found&&saved.Length==0)sb.Append("候補なし・未確認\n");
  }
  return sb.ToString();
 }
 string Encode(){
  var b=new StringBuilder("DRAFT1\n"+hashes.ToString()+"\n");
  for(int i=1;i<=Count;i++)if(accepted.Contains(i))b.Append(i.ToString(CultureInfo.InvariantCulture)+",");
  if(notes.Count>0){
   b.Replace("DRAFT1",edits.Count==0?"DRAFT2":"DRAFT3",0,6);
   for(int i=1;i<=Count;i++)if(notes.ContainsKey(i))b.Append("\n"+i.ToString(CultureInfo.InvariantCulture)+"|"+(edits.Count==0?"":AppliedField(i).ToString(CultureInfo.InvariantCulture)+"|")+Convert.ToBase64String(new UTF8Encoding(false,true).GetBytes(Note(i))));
  }
  if(reviewedOnly.Count>0){
   b.Insert(0,"DRAFT4\n");
   b.Append("\nREVIEW|");
   for(int i=1;i<=Count;i++)if(ReviewedOnly(i))b.Append(i.ToString(CultureInfo.InvariantCulture)+",");
  }
  if(home.Count>0){
   var prefix=new StringBuilder("DRAFT5|");
   for(int i=1;i<=Count;i++)if(HomeConfirmed(i))prefix.Append(i.ToString(CultureInfo.InvariantCulture)+",");
   b.Insert(0,prefix.ToString()+"\n");
  }
  return b.ToString();
 }
 internal bool HasSpare{get;private set;}
 internal bool HasMultipleVersions{get{return VisitStore.MultipleDrafts(revisions);}}
 public bool IsSpare{get;private set;}
 internal string SaveSpare(){return SaveSpareFromForm(null);}
 static void AppendStageHash(StringBuilder target,string stage){
  byte[] data=Encoding.UTF8.GetBytes(stage);
  try{using(var sha=SHA256.Create())target.Append(Convert.ToBase64String(sha.ComputeHash(data)));}
  finally{Array.Clear(data,0,data.Length);}
 }
 // Revalidate every protected block and ordered transcript. Keep the source lease
 // through the version check and commit without rebuilding the entire review UI model.
 string CommitChecked(bool spare,string previous,Action progress){
  var store=new VisitStore(folder);
  var observed=new StringBuilder();
  string saved=null;
  VisitSession.VerifyForSave(folder,stage=>{AppendStageHash(observed,stage);if(progress!=null)progress();},()=>{
   if(observed.Length==0||observed.ToString()!=hashes.ToString())throw new InvalidDataException("CHANGED");
   string snapshot=store.DraftSnapshot();
   if(!spare&&snapshot!=revisions)throw new RevisionConflict();
   string content=Encode();
   if(IsSpare==spare&&SameSavedContent(store,previous,content)){saved=previous;return;}
   string digest=DigestOfRevision(content);
   saved=store.SaveText(spare?"spare":"draft",content);
   if(!spare)revisions=store.DraftSnapshot();
   IsSpare=spare;BaseRevision=saved;baselineDigest=digest;
  });
  return saved;
 }
 internal string SaveSpareFromForm(string previous,Action progress=null){return CommitChecked(true,previous,progress);}
 string baselineDigest;
 static string DigestOfRevision(string content){
  byte[] bytes=Encoding.UTF8.GetBytes(content);
  try{using(var sha=SHA256.Create())return Convert.ToBase64String(sha.ComputeHash(bytes));}
  finally{Array.Clear(bytes,0,bytes.Length);}
 }
 bool SameSavedContent(VisitStore store,string previous,string content){
  if(String.IsNullOrEmpty(previous)||previous!=BaseRevision)return false;
  string stored=store.ReadText(previous);
  if(DigestOfRevision(stored)!=baselineDigest)throw new InvalidDataException("CHANGED");
  if(stored!=content)return false;
  return true;
 }
 public string Save(){return SaveFromForm(null);}
 internal string SaveFromForm(string previous,Action progress=null){
  if(IsSpare)throw new RevisionConflict();
  return CommitChecked(false,previous,progress);
 }
 public static VisitDraft Restore(string folder,string name){return RestoreTracked(folder,name,System.Threading.CancellationToken.None,null);}
 internal static VisitDraft RestoreTracked(string folder,string name,System.Threading.CancellationToken cancel,Action progress){
  if(!Regex.IsMatch(name,@"\A(?:draft|spare)-[0-9a-f]{32}\z"))throw new InvalidDataException("NAME");
  var d=OpenTracked(folder,cancel,progress);cancel.ThrowIfCancellationRequested();string raw=new VisitStore(d.folder).ReadText(name);
  string original=raw,homeIds="";
  if(raw.StartsWith("DRAFT5|",StringComparison.Ordinal)){
   int end=raw.IndexOf('\n');
   if(end<=7)throw new InvalidDataException("HOME");
   homeIds=raw.Substring(7,end-7);raw=raw.Substring(end+1);
  }
  string body=raw,review="";
  if(raw.StartsWith("DRAFT4\n",StringComparison.Ordinal)){
   int end=raw.LastIndexOf("\nREVIEW|",StringComparison.Ordinal);
   if(end<7)throw new InvalidDataException("REVIEW");
   body=raw.Substring(7,end-7);review=raw.Substring(end+8);
  }
  string[] lines=body.Split('\n');
  if(lines.Length<3||(lines[0]!="DRAFT1"&&lines[0]!="DRAFT2"&&lines[0]!="DRAFT3")||lines[1]!=d.hashes.ToString())throw new InvalidDataException("CHANGED");
  // Validate the original format before reopening any formerly accepted link.
  d.validatingStored=true;
  foreach(string n in lines[2].Split(','))if(n.Length>0){
   int i=int.Parse(n,CultureInfo.InvariantCulture);
   d.Confirm(i,d.At(i).SuggestedField);
  }
  for(int j=3;j<lines.Length;j++){
   string[] p=lines[j].Split('|');
   bool edited=lines[0]=="DRAFT3";
   if(p.Length!=(edited?3:2))throw new InvalidDataException("NOTE");
   int id=int.Parse(p[0],CultureInfo.InvariantCulture);
   d.Annotate(id,new UTF8Encoding(false,true).GetString(Convert.FromBase64String(p[p.Length-1])));
   if(edited&&p[1]!="0")d.ApplyNote(id,int.Parse(p[1],CultureInfo.InvariantCulture),d.Note(id));
  }
  foreach(string value in review.Split(','))if(value.Length>0){
   int id=int.Parse(value,CultureInfo.InvariantCulture);
   if(!d.LegacyEligible(id))throw new InvalidDataException("REVIEW");
   d.reviewedOnly.Add(id);
  }
  foreach(string value in homeIds.Split(','))if(value.Length>0)d.ToggleHome(int.Parse(value,CultureInfo.InvariantCulture));
  if(original!=d.Encode())throw new InvalidDataException("FORMAT");
  d.validatingStored=false;
  d.ReopenedNight=d.accepted.RemoveWhere(id=>d.At(id).NightConflict);
  foreach(var row in d.items){
   if(!d.Confirmed(row.Id)||!Change.IsMatch(row.Text)||d.FindPrior(row.Id)!=0)continue;
   d.validatingStored=true;
   int old=d.FindPrior(row.Id);
   d.validatingStored=false;

   if(old==0)throw new InvalidDataException("PRIOR");
   d.accepted.Remove(old);
   d.accepted.Remove(row.Id);d.edits.Remove(row.Id);
   d.ReopenedCorrections++;
  }
  d.ReopenedForReview=d.reviewedOnly.RemoveWhere(id=>d.SplitMember(id)||d.At(id).CountUncertain||NeedsAttention(d.At(id).Text));
  d.BaseRevision=name;d.baselineDigest=DigestOfRevision(original);
  d.IsSpare=name.StartsWith("spare-",StringComparison.Ordinal);return d;
 }
}

















