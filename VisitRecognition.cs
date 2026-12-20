using System;
using System.IO;
using System.Text;
using System.Globalization;
using System.Security.Cryptography;
using System.Text.RegularExpressions;

public sealed class RecognitionHeld:InvalidOperationException {
 internal readonly bool LowCapacity;
 internal readonly string InputIssue;
 internal RecognitionHeld(string unavailable):this(){InputIssue=unavailable;}
 internal readonly string CapacityDetail="";
 internal RecognitionHeld(ulong free,ulong commit):this(true){CapacityDetail=VisitCapacity.Shortage(free,commit);InputIssue="V717　メモリ不足です。"+CapacityDetail;}
 public RecognitionHeld():base("HOLD"){}
 internal RecognitionHeld(bool low):base("HOLD"){LowCapacity=low;}
}
public interface IRetryCapacityCheck {
 void CheckBeforeRetryRead();
}
public interface IVisitRecognizer {
 string Recognize(byte[] wav);
}
public sealed partial class VisitSession {
 int recognizedBytes;
 string deferredPacket;
 internal volatile string RecognitionPhase="R01";
 internal const int Group=12;
 public int RecognizedBytes { get { lock(gate)return recognizedBytes; } }
 static int Ms(string s){
  return checked((int)(TimeSpan.ParseExact(s,@"hh\:mm\:ss\.fff",CultureInfo.InvariantCulture).Ticks/TimeSpan.TicksPerMillisecond));
 }
 static string Timed(string output,int start,int bytes,byte[] packet){
  int signal=0;
  if(String.IsNullOrWhiteSpace(output)||output.Length>180000)throw new InvalidDataException("EMPTY_OR_LIMIT");
  var rows=new StringBuilder();
  int previous=-1;
  foreach(string line in output.Split(new[]{'\r','\n'},StringSplitOptions.RemoveEmptyEntries)){
   if(String.IsNullOrWhiteSpace(line))continue;
   var m=Regex.Match(line,@"^\s*\[([0-9]{2}:[0-9]{2}:[0-9]{2}\.[0-9]{3}) --> ([0-9]{2}:[0-9]{2}:[0-9]{2}\.[0-9]{3})\]\s*(.+?)\s*$");
   if(!m.Success||line.IndexOfAny(new[]{'\uFFFD','\0','\t'})>=0)throw new InvalidDataException("FORMAT");
   int a=Ms(m.Groups[1].Value),b=Ms(m.Groups[2].Value);
   if(a<previous||b<=a||a*32L>=bytes||String.IsNullOrWhiteSpace(m.Groups[3].Value))throw new InvalidDataException("TIME");
   previous=a;
   // Starts are ordered. Reuse the next nonzero byte even for overlapping subtitles.
   int end=(int)Math.Min((long)bytes,b*32L);
   signal=Math.Max(signal,a*32);
   while(signal<end&&packet[44+signal]==0)signal++;
   string type=signal>=end?"ZERO_SPAN":b*32L>bytes?"CHECK_END":"OK";
   rows.AppendFormat(CultureInfo.InvariantCulture,"{0}\t{1}\t{2}\t{3}\n",start+a*32,start+end,type,m.Groups[3].Value);
  }
  if(previous<0)throw new InvalidDataException("NO_ROWS");
  return rows.ToString();
 }
 // One in-flight range. Release the gate during recognition so capture can continue.
 internal static bool AllZero(byte[] pcm,int start){
  if(pcm==null||start<0||start>=pcm.Length||(pcm.Length-start)%2!=0)return false;
  for(int i=start;i<pcm.Length;i++)if(pcm[i]!=0)return false;
  return true;
 }
 public bool RecognizeNext(IVisitRecognizer engine){
  int first,count,start;
  lock(gate){
   if(failed||busy||engine==null)throw new InvalidOperationException();
   first=transcribed;count=Math.Min(Group,next-first);start=recognizedBytes;
   // A full group may be formed by the final drain before device release.
   if(count==0||(!closed&&(draining||count<Group)))return false;
   busy=true;
  }
  FileStream lease=null;
  byte[] packet=null;
  try{
   RecognitionPhase="R01";
   lease=store.RecognitionLease();
   store.RequireUncommitted(Key("stage-",first));
   RecognitionPhase="R02";
   // Only defer re-reading an already fingerprinted packet. Recheck its hash after recovery.
   var capacity=engine as IRetryCapacityCheck;
   if(deferredPacket!=null&&capacity!=null)capacity.CheckBeforeRetryRead();
   int bytes=0;
   using(var buf=new MemoryStream(44+160000*count)){
    try{
     using(var w=new BinaryWriter(buf,Encoding.ASCII,true)){
      w.Write(0x46464952);w.Write(0);w.Write(0x45564157);w.Write(0x20746d66);
      w.Write(16);w.Write((short)1);w.Write((short)1);w.Write(16000);w.Write(32000);
      w.Write((short)2);w.Write((short)16);w.Write(0x61746164);w.Write(0);
      for(int j=0;j<count;j++){
       byte[] part=store.Load(Key("sound-",first+j));
       try{
        if(part.Length==0||part.Length>160000||part.Length%2!=0)throw new InvalidDataException("BLOCK");
        CheckReceived(first+j,part);
        w.Write(part);bytes+=part.Length;
       }finally{Array.Clear(part,0,part.Length);}
      }
      buf.Position=4;w.Write(36+bytes);buf.Position=40;w.Write(bytes);w.Flush();
      // Transfer a full buffer to the outer finally. Partial packets must not include padding.
      packet=buf.Length==buf.Capacity?buf.GetBuffer():buf.ToArray();
     }
    }finally{
     var backing=buf.GetBuffer();
     if(!Object.ReferenceEquals(backing,packet))Array.Clear(backing,0,backing.Length);
    }
   }
   string hash;
   using(var sha=SHA256.Create())hash=BitConverter.ToString(sha.ComputeHash(packet,44,bytes)).Replace("-","");
   lock(gate){if(failed||start+bytes>offset)throw new InvalidDataException("INTERRUPTED");}
   RecognitionPhase="R03";
   CheckRange(first,hash);
   if(deferredPacket!=null&&deferredPacket!=hash)throw new InvalidDataException("CHANGED");
   string output;
   try{output=engine.Recognize(packet);}
   catch(RecognitionHeld){deferredPacket=hash;throw;}
   deferredPacket=null;
   RecognitionPhase="R04";
   string rows;
   // Preserve absolute offsets for verified digital silence without inventing speech.
   if(output==String.Empty&&AllZero(packet,44)){
    rows=String.Format(CultureInfo.InvariantCulture,"{0}\t{1}\tZERO_PCM\t-\n",start,start+bytes);
   }else
   if(output!=null&&output.Length<=180000&&String.IsNullOrWhiteSpace(output)&&start>0&&bytes<=64000){
    lock(gate){
     if(!closed||failed||first+count!=next||start+bytes!=offset)throw new InvalidDataException("EMPTY");
    }
    rows=String.Format(CultureInfo.InvariantCulture,"{0}\t{1}\tNO_TEXT\t-\n",start,start+bytes);
   }else rows=Timed(output,start,bytes,packet);
   string header=String.Format(CultureInfo.InvariantCulture,"V3|{0}|{1}|{2}|{3}|{4}\n",first,count,start,bytes,hash);
   byte[] stage=new UTF8Encoding(false,true).GetBytes(header+rows);
   try{
    lock(gate){
     if(failed||first!=transcribed||start!=recognizedBytes||start+bytes>offset||(closed&&first+count==next&&start+bytes!=offset))throw new InvalidDataException("INTERRUPTED");
     RecognitionPhase="R05";
     store.Save(Key("stage-",first),stage);
     for(int i=0;i<count;i++)receivedHashes.Remove(first+i);
     transcribed+=count;recognizedBytes+=bytes;
    }
   }finally{Array.Clear(stage,0,stage.Length);}
   return true;
  }finally{
   if(packet!=null)Array.Clear(packet,0,packet.Length);
   try{if(lease!=null)lease.Dispose();}finally{lock(gate)busy=false;}
  }
 }
}







public interface IResumePreflight {
 void CheckBeforeClaim();
}
