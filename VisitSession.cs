using System;
using System.IO;
using System.Text;
using System.Globalization;

// One writer per interview. Accept only contiguous 16 kHz mono 16-bit PCM.
public sealed partial class VisitSession {
 readonly VisitStore store;
 readonly object gate=new object();
 string audioProof="PCM2";
 internal string AudioProof{get{return audioProof;}}
 readonly System.Collections.Generic.Dictionary<int,string> receivedHashes=new System.Collections.Generic.Dictionary<int,string>();
 static string AudioHash(byte[] pcm){
  using(var h=System.Security.Cryptography.SHA256.Create())return Convert.ToBase64String(h.ComputeHash(pcm));
 }
 internal bool ReceiptVerified{get;private set;}
 void CheckReceived(int index,byte[] data){
  string expected;
  lock(gate){if(!receivedHashes.TryGetValue(index,out expected))return;}
  if(AudioHash(data)!=expected)throw new InvalidDataException("CHANGED");
 }
 int next, offset, transcribed;
 bool closed, failed, busy;
 public VisitSession(string folder){
  store=new VisitStore(folder);
  if(Directory.GetFileSystemEntries(folder).Length!=0)throw new IOException("NOT_EMPTY");
  store.Save("source",Encoding.ASCII.GetBytes("PCM16LE|16000|1"));
 }
 static string Key(string prefix,int index){return prefix+index.ToString("D6",CultureInfo.InvariantCulture);}
 internal const int StopBytes=90*60*32000;
 internal const int MaxDrainedBytes=StopBytes+20*3200;
 public void Append(int startByte,byte[] pcm){AppendCore(startByte,pcm,StopBytes);}
 bool draining;
 internal void AppendTail(int startByte,byte[] pcm){
  lock(gate){
   draining=true;
   AppendCore(startByte,pcm,MaxDrainedBytes);
  }
 }
 void AppendCore(int startByte,byte[] pcm,int limit){
  lock(gate){
   if(failed||closed)throw new InvalidOperationException();
   try{
    if(startByte!=offset||pcm==null||pcm.Length==0||pcm.Length>160000||pcm.Length%2!=0||offset>limit-pcm.Length||next>=1000000)throw new InvalidDataException("PCM");
    string digest=AudioHash(pcm);
    string updated=Chain(audioProof,digest);
    receivedHashes.Add(next,digest);
    store.Save(Key("sound-",next),pcm);
    audioProof=updated;
    offset+=pcm.Length;next++;
   }catch{failed=true;throw;}
  }
 }
 internal void MarkInterrupted(){MarkInterruptedWithCause("");}
 internal void MarkInterruptedWithCause(string cause){
  if(cause!=""&&cause!="STOP"&&cause!="INPUT")throw new InvalidDataException();
  lock(gate){
   failed=true;
   if(closed||next==0)return;
   string marker=String.Format(CultureInfo.InvariantCulture,"{0}|{1}|{2}",next,offset,audioProof);
   store.Save("interrupted",Encoding.ASCII.GetBytes(cause==""?"I2|"+marker:"I3|"+marker+"|"+cause));
  }
 }
 public void Stop(int receivedBytes,bool cleanDrain){
  lock(gate){
   if(failed||closed)throw new InvalidOperationException();
   try{
    if(!cleanDrain||offset==0||offset!=receivedBytes)throw new InvalidDataException("DRAIN");
    store.Save("complete",Encoding.ASCII.GetBytes(string.Format(CultureInfo.InvariantCulture,"C2|{0}|{1}|{2}",next,offset,audioProof)));
    closed=true;
   }catch{failed=true;throw;}
  }
 }
 public string SaveDraft(string body){
  lock(gate){
   if(failed||busy||!closed||transcribed!=next||string.IsNullOrWhiteSpace(body))throw new InvalidOperationException();
   return store.SaveText("draft",body);
  }
 }
}




