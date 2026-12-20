using System;
using System.IO;
using System.Globalization;
using System.Security.Cryptography;
using System.Media;

public sealed partial class VisitDraft {
 static int Number(string s){return int.Parse(s,CultureInfo.InvariantCulture);}
 // Playback context is not a change to the protected transcript or its evidence times.
 internal int TimePairEnd(int id){
  if(At(id).TimeReply!=null)return id;
  return id<Count&&At(id+1).TimeReply!=null?id+1:0;
 }
 internal int PlaybackPairEnd(int id){
  int second=TimePairEnd(id);
  if(second==0)second=SplitFrequency(id)?id:SplitFrequency(id+1)?id+1:0;
  if(second==0||SplitFrequency(second-1)||SplitFrequency(second+1))return 0;
  var a=At(second-1);var b=At(second);
  if(a.CheckEnd||b.CheckEnd||b.EndByte-a.EndByte>13*32000||b.StartByte-a.StartByte>13*32000||
     b.EndByte-a.StartByte>73*32000)return 0;
  return second;
 }
 internal int PlaybackEnd(int id){
  var row=At(id);
  var last=audioIndex[audioIndex.Count-1];
  int total=Number(last[3])+Number(last[4]);
  int pair=PlaybackPairEnd(id);if(pair!=0)row=At(pair);
  int end=Math.Min(total,row.EndByte+64000);
  if(!row.CheckEnd||row.MissingText||end==total)return end;
  int ceiling=Math.Min(total,row.EndByte+15*32000);
  for(int next=id+1;next<=Count;next++){
   int position=At(next).StartByte;
   if(position>=row.EndByte)return Math.Max(end,Math.Min(ceiling,position+64000));
  }
  return ceiling;
 }
 public byte[] EvidenceWave(int id,out int start){
  return ReadEvidence(id,out start,System.Threading.CancellationToken.None);
 }
 internal byte[] ReadEvidence(int id,out int start,System.Threading.CancellationToken cancel){
  cancel.ThrowIfCancellationRequested();
  var row=At(id);
  int pair=PlaybackPairEnd(id);if(pair!=0)row=At(pair-1);
  start=Math.Max(0,row.StartByte-64000);
  return ReadRange(start,PlaybackEnd(id),cancel);
 }
 internal byte[] ReadExchange(int first,int last,System.Threading.CancellationToken cancel){
  if(first<1||last>Count||last<=first||last-first>12)throw new InvalidDataException();
  for(int i=first;i<=last;i++){
   var row=At(i);
   if(row.CheckEnd||LegacySilent(i)||ContextHold(i)||row.EndByte<=row.StartByte)throw new InvalidDataException();
   if(i>first){
    int gap=row.StartByte-At(i-1).EndByte;
    if(gap<0||gap>5*32000)throw new InvalidDataException();
   }
  }
  return ReadRange(At(first).StartByte,At(last).EndByte,cancel);
 }
 byte[] ReadRange(int start,int end,System.Threading.CancellationToken cancel){
  cancel.ThrowIfCancellationRequested();
  int length=end-start;
  if(length<=0||length>77*32000)throw new InvalidDataException();

  var store=new VisitStore(folder);
  byte[] wave=new byte[44+length];
  try{
   using(var w=new BinaryWriter(new MemoryStream(wave))){
    w.Write(0x46464952);w.Write(length+36);w.Write(0x45564157);w.Write(0x20746d66);
    w.Write(16);w.Write((short)1);w.Write((short)1);w.Write(16000);w.Write(32000);
    w.Write((short)2);w.Write((short)16);w.Write(0x61746164);w.Write(length);
    foreach(var h in audioIndex){
     int pos=Number(h[3]),limit=pos+Number(h[4]);
     if(limit<=start)continue;
     if(pos>=end)break;
     using(var sha=SHA256.Create()){
      for(int j=0;j<Number(h[2]);j++){
       cancel.ThrowIfCancellationRequested();
       var part=store.Load("sound-"+(Number(h[1])+j).ToString("D6",CultureInfo.InvariantCulture));
       try{
        if(part.Length<2||part.Length>160000||part.Length%2!=0||part.Length>limit-pos)throw new InvalidDataException();
        sha.TransformBlock(part,0,part.Length,null,0);
        int a=Math.Max(start,pos),b=Math.Min(end,pos+part.Length);
        if(b>a){
         if(w.BaseStream.Position!=44+a-start)throw new InvalidDataException();
         w.Write(part,a-pos,b-a);
        }
        pos+=part.Length;
       }finally{Array.Clear(part,0,part.Length);}
      }
      sha.TransformFinalBlock(new byte[0],0,0);
      if(pos!=limit||BitConverter.ToString(sha.Hash).Replace("-","")!=h[5])throw new InvalidDataException();
     }
    }
    if(w.BaseStream.Position!=wave.Length)throw new InvalidDataException();
   }
   cancel.ThrowIfCancellationRequested();
   return wave;
  }catch{Array.Clear(wave,0,wave.Length);throw;}
 }
}
public interface IVisitPlayback {void Play(byte[] data);void Stop();}
internal sealed class VisitPlayback:IVisitPlayback {
 SoundPlayer player;
 MemoryStream stream;
 public void Play(byte[] data){
  stream=new MemoryStream(data,false);
  player=new SoundPlayer(stream);
  player.Load();player.Play();
 }
 public void Stop(){
  var current=player;var source=stream;
  player=null;stream=null;
  try{if(current!=null)current.Stop();}
  finally{
   try{if(current!=null)current.Dispose();}
   finally{if(source!=null)source.Dispose();}
  }
 }
}

