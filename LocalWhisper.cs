using System;
using System.Diagnostics;
using System.IO;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Security.Cryptography;

public sealed class LocalWhisper : IDisposable,IVisitRecognizer,IResumePreflight,IRetryCapacityCheck {
 void IRetryCapacityCheck.CheckBeforeRetryRead(){VisitCapacity.BeforeRetryRead(cancel);}
 public void CheckBeforeClaim(){
  cancel.ThrowIfCancellationRequested();
  if(!allow())throw new RecognitionHeld();
 }
 readonly string bin,model;
 readonly FileStream[] verified=new FileStream[pinned.Length];
 readonly object lifetime=new object();
 bool disposed;
 public void Dispose(){
  lock(lifetime){
   if(disposed)return;
   disposed=true;
   foreach(var file in verified)if(file!=null)file.Dispose();
  }
 }
 readonly Func<bool> allow;
 readonly CancellationToken cancel;
 static readonly object singleton=new object();
 public LocalWhisper(string root,Func<bool> resourcesAndConsent,CancellationToken token){
  if(resourcesAndConsent==null)throw new InvalidOperationException();
  allow=resourcesAndConsent;cancel=token;
  root=Path.GetFullPath(root);
  if(root.StartsWith(@"\\")||new DriveInfo(Path.GetPathRoot(root)).DriveType!=DriveType.Fixed||root.IndexOf('"')>=0)throw new IOException("ROOT");
  bin=Path.Combine(root,@"bin\whisper");
  model=Path.Combine(root,@"models\ggml-large-v3-turbo-q5_0.bin");
  for(var d=new DirectoryInfo(bin);d!=null;d=d.Parent)NoLink(d.FullName);
  NoLink(Path.GetDirectoryName(model));
  if(Directory.GetFiles(bin).Length!=6)throw new IOException("LAYOUT");
  cancel.ThrowIfCancellationRequested();
  try{using(var sha=SHA256.Create()){
   byte[] buffer=new byte[65536];
   for(int i=0;i<pinned.Length;i++){string item=pinned[i];
    string path=Path.Combine(root,item.Substring(66));NoLink(path);
    var stream=verified[i]=new FileStream(path,FileMode.Open,FileAccess.Read,FileShare.Read,buffer.Length,FileOptions.SequentialScan);
     if(HashFile(stream,sha,buffer,token)!=item.Substring(0,64))throw new IOException("HASH");
   }
  }}catch{Dispose();throw;}
 }
 internal static string HashFile(Stream stream,SHA256 sha,byte[] buffer,CancellationToken token){
  sha.Initialize();
  while(true){
   token.ThrowIfCancellationRequested();
   int count=stream.Read(buffer,0,buffer.Length);
   if(count==0)break;
   sha.TransformBlock(buffer,0,count,null,0);
  }
  token.ThrowIfCancellationRequested();
  sha.TransformFinalBlock(new byte[0],0,0);
  return BitConverter.ToString(sha.Hash).Replace("-","");
 }
 static void NoLink(string p){if((File.GetAttributes(p)&FileAttributes.ReparsePoint)!=0)throw new IOException("LINK");}
 static async Task<string> ReadBounded(StreamReader reader){
  var text=new StringBuilder();
  var chunk=new char[4096];int n;
  while((n=await reader.ReadAsync(chunk,0,chunk.Length).ConfigureAwait(false))>0){
   if(text.Length+n>180000)throw new IOException("OUTPUT_LIMIT");
   text.Append(chunk,0,n);
  }
  return text.ToString();
 }
 public string Recognize(byte[] wav){
  if(!Monitor.TryEnter(lifetime))throw new InvalidOperationException("BUSY");
  try{if(disposed)throw new ObjectDisposedException("LocalWhisper");return RunVerified(wav);}finally{Monitor.Exit(lifetime);}
 }
 string RunVerified(byte[] wav){
  if(!Monitor.TryEnter(singleton))throw new InvalidOperationException("BUSY");
  try{
   cancel.ThrowIfCancellationRequested();
   if(wav==null||wav.Length<=44||wav.Length>1920044)throw new InvalidDataException("SIZE");
   if(!allow())throw new RecognitionHeld();
   if(VisitSession.AllZero(wav,44))return String.Empty;
   // The native CLI can lose non-ASCII characters in argv. Keep the verified cwd and use an ASCII model argument.
   const string relativeModel=@"..\..\models\ggml-large-v3-turbo-q5_0.bin";
   if(!String.Equals(Path.GetFullPath(Path.Combine(bin,relativeModel)),model,StringComparison.OrdinalIgnoreCase))throw new IOException("MODEL_PATH");
   for(var d=new DirectoryInfo(bin);d!=null;d=d.Parent)NoLink(d.FullName);
   NoLink(Path.GetDirectoryName(model));
   if(Directory.GetFiles(bin).Length!=6)throw new IOException("LAYOUT");
   foreach(var file in verified)NoLink(file.Name);
   var pi=new ProcessStartInfo(Path.Combine(bin,"whisper-cli.exe"),"-m \""+relativeModel+"\" -l ja -t 8 -bs 2 --prompt \"地域包括支援センター。ご本人とご家族。訪問介護、デイサービス、配食サービス、福祉用具、ケアマネジャー。\" -f - -of NUL");
   pi.WorkingDirectory=bin;pi.UseShellExecute=false;pi.CreateNoWindow=true;
   pi.RedirectStandardInput=pi.RedirectStandardOutput=pi.RedirectStandardError=true;
   pi.StandardOutputEncoding=new UTF8Encoding(false,true);
   cancel.ThrowIfCancellationRequested();
   using(var child=Process.Start(pi))return Exchange(child,wav,cancel);
  }finally{Monitor.Exit(singleton);}
 }
 static string Exchange(Process child,byte[] wav,CancellationToken cancel){
    Stream pipe=null;
    Task writing=null;
    try{
     cancel.ThrowIfCancellationRequested();
     var output=ReadBounded(child.StandardOutput);
     var err=child.StandardError.BaseStream.CopyToAsync(Stream.Null);
     pipe=child.StandardInput.BaseStream;
     writing=pipe.WriteAsync(wav,0,wav.Length);
     if(!writing.Wait(30000,cancel))throw new TimeoutException();
     pipe.Dispose();pipe=null;
     var clock=Stopwatch.StartNew();
     while(!child.WaitForExit(100)){
      cancel.ThrowIfCancellationRequested();
      if(output.IsFaulted||err.IsFaulted||clock.ElapsedMilliseconds>300000)throw new IOException("ENGINE_STOP");
     }
     if(child.ExitCode!=0||!Task.WaitAll(new Task[]{output,err},5000,cancel))throw new IOException("ENGINE_EXIT");
     cancel.ThrowIfCancellationRequested();
     return output.Result;
    }finally{
     // Release a blocked pipe writer by closing its reader before disposing stdin.
     if(!child.HasExited){
      try{child.Kill();}catch(InvalidOperationException){if(!child.HasExited)throw;}
      if(!child.WaitForExit(5000))throw new IOException("STOP_UNKNOWN");
     }
     if(pipe!=null){
      try{
       if(writing!=null&&!writing.Wait(5000))throw new IOException("PIPE_UNKNOWN");
      }catch(AggregateException){ /* broken pipe after child exit */ }
      finally{pipe.Dispose();}
     }
    }
 }
 static readonly string[] pinned={
  @"E912E19071C32D673A81DE4AAB058D36328CC6B0C59C75889A0BA4C65FD6A4E6  bin\whisper\ggml-base.dll",
  @"341ED96E2520EF9B44509F18B5AC4F60D171E47A6C55AB390D704EA7B06AE617  bin\whisper\ggml-cpu.dll",
  @"F91EF57CFD6D2F07A5FC33E5DCA114B3DC3ABE8495F47B46DFBE178D6D775C37  bin\whisper\ggml.dll",
  @"DE23DB1694A3C7A4A735E7ECD3D214B2023CC2267922C6C35D30C7FC7370D677  bin\whisper\SDL2.dll",
  @"B7C6DC2E999A80BC2D23CD4C76701211F392AE55D5CABDF0D45EB2CA4FAF09AF  bin\whisper\whisper-cli.exe",
  @"BBECEED370799687A363244EDC583BAC3DC5D472F5BD14691A26F22C7E710BB8  bin\whisper\whisper.dll",
  @"394221709CD5AD1F40C46E6031CA61BCE88931E6E088C188294C6D5A55FFA7E2  models\ggml-large-v3-turbo-q5_0.bin",
 };}


