using System;
using System.Runtime.InteropServices;
using System.Threading;

public static class VisitCapacity {
 [StructLayout(LayoutKind.Sequential)]
 struct Info {
  public uint cb;
  public UIntPtr commit,limit,peak,physical,available,cache,kernel,paged,nonpaged,page;
  public uint handles,processes,threads;
 }
 [DllImport("psapi.dll",SetLastError=true)]
 static extern bool GetPerformanceInfo(out Info info,uint size);
 const ulong PhysicalMinimum=4336,CommitMinimum=5036;
 internal static string Shortage(ulong free,ulong commit){
  string a=free<PhysicalMinimum?"物理メモリの空き "+free+" MiB（必要 "+PhysicalMinimum+" MiB）":"";
  string b=commit<CommitMinimum?"Windowsの割り当て余力 "+commit+" MiB（必要 "+CommitMinimum+" MiB）":"";
  return a==""&&b==""?"":" 判定時の不足項目　"+a+(a!=""&&b!=""?" ／ ":"")+b;
 }
 internal static string StartupIssue(){
  ulong free,commit;
  if(!Measure(out free,out commit))return "V717　メモリの空きを測定できません。";
  return Enough(free,commit)?null:"V717　メモリ不足です。他の処理が終わってから再確認してください。"+Shortage(free,commit);
 }
 internal static bool PermitInput(){
  ulong free,commit;
  bool measured=Measure(out free,out commit);
  RequireInput(measured,free,commit);
  return true;
 }
 internal static void RequireInput(bool measured,ulong free,ulong commit){
  if(!measured)throw new RecognitionHeld("V717　メモリの空きを測定できません。");
  if(!Enough(free,commit))throw new RecognitionHeld(free,commit);
 }
 public static bool Enough(ulong freeMiB,ulong commitMiB){
  return freeMiB>=PhysicalMinimum&&commitMiB>=CommitMinimum;
 }
 public static bool Sample(out ulong freeMiB,out ulong commitMiB){
  return Measure(out freeMiB,out commitMiB)&&Enough(freeMiB,commitMiB);
 }
 static bool Measure(out ulong freeMiB,out ulong commitMiB){
  freeMiB=commitMiB=0;
  try{
   Info i;
   if(!GetPerformanceInfo(out i,(uint)Marshal.SizeOf(typeof(Info))))return false;
   ulong size=i.page.ToUInt64(),used=i.commit.ToUInt64(),limit=i.limit.ToUInt64();
   if(size==0||used>=limit||i.available.ToUInt64()>i.physical.ToUInt64())return false;
   checked{
    freeMiB=i.available.ToUInt64()*size/1048576;
    commitMiB=(limit-used)*size/1048576;
   }
   return true;
  }catch{return false;}
 }
 public static bool Current(){ulong free,commit;return Sample(out free,out commit);}
 internal static void CheckRetry(bool measured,ulong free,ulong commit){
  if(!measured)throw new RecognitionHeld();
  if(!Enough(free,commit))throw new RecognitionHeld(free,commit);
 }
 internal static void BeforeRetryRead(CancellationToken cancel){
  cancel.ThrowIfCancellationRequested();
  ulong free,commit;
  bool measured=Measure(out free,out commit);
  CheckRetry(measured,free,commit);
 }
 public static bool BeforeLiveEngine(CancellationToken cancel){
  for(int i=0;i<4;i++){
   if(i!=0&&cancel.WaitHandle.WaitOne(1000))return false;
   cancel.ThrowIfCancellationRequested();
   ulong free,commit;
   if(!Measure(out free,out commit))return false;
   if(!Enough(free,commit))throw new RecognitionHeld(free,commit);
  }
  return true;
 }
 public static bool BeforeEngine(CancellationToken cancel){
  for(int i=0;i<4;i++){
   if(i!=0&&cancel.WaitHandle.WaitOne(1000))return false;
   if(cancel.IsCancellationRequested||!Current())return false;
  }
  return true;
 }
}

