using System;
using System.IO;
using System.Text;
using System.Security.Cryptography;
using System.Text.RegularExpressions;
using System.Linq;
public sealed class VisitStore {
 readonly string folder;
 readonly string id;
 public VisitStore(string path){
  folder=Path.GetFullPath(path);
  id=Path.GetFileName(folder);
  if(!Regex.IsMatch(id,@"^[a-f0-9]{32}\z"))throw new InvalidDataException("ID");
  Validate();
 }
 void Validate(){
  for(var d=new DirectoryInfo(folder);d!=null;d=d.Parent)
   if((d.Attributes&FileAttributes.ReparsePoint)!=0)throw new IOException("LINK");
 }
 string FileFor(string name){
  Validate();
  if(!Regex.IsMatch(name,@"^(sound-[0-9]{6}|stage-[0-9]{6}|hold-[0-9]{6}|claim-[0-9]{6}|capture|interrupted|complete|ready|source|subtitle|spare-[a-f0-9]{32}|draft-[a-f0-9]{32}|record-[a-f0-9]{32})\z"))throw new InvalidDataException("TYPE");
  string file=Path.Combine(folder,name+".dpapi");
  if(File.Exists(file)&&(File.GetAttributes(file)&FileAttributes.ReparsePoint)!=0)throw new IOException("LINK");
  return file;
 }
 byte[] Purpose(string name){return Encoding.UTF8.GetBytes("VISIT-PCM-V1|"+id+"|"+name);}
 static byte[] Unseal(string file,byte[] context){
  using(var s=new FileStream(file,FileMode.Open,FileAccess.Read,FileShare.Read)){
   if(s.Length<16||s.Length>1048576)throw new InvalidDataException("SIZE");
   using(var r=new BinaryReader(s))
    return ProtectedData.Unprotect(r.ReadBytes((int)s.Length),context,DataProtectionScope.CurrentUser);
  }
 }
 // Each snapshot entry ends with a semicolon outside the name and Base64 hash.
 internal static bool MultipleDrafts(string snapshot){
  if(String.IsNullOrEmpty(snapshot))return false;
  int first=snapshot.IndexOf(';');
  return first>=0&&snapshot.IndexOf(';',first+1)>=0;
 }
 internal string DraftSnapshot(){
  Validate();
  var result=new StringBuilder();
  using(var sha=SHA256.Create()){
   foreach(var path in Directory.GetFiles(folder,"draft-*.dpapi").OrderBy(p=>p,StringComparer.Ordinal)){
    string name=Path.GetFileNameWithoutExtension(path);
    using(var stream=File.OpenRead(FileFor(name))){
     if(stream.Length<16||stream.Length>1048576)throw new InvalidDataException("SIZE");
     result.Append(name).Append(':').Append(Convert.ToBase64String(sha.ComputeHash(stream))).Append(';');
    }
   }
  }
  return result.ToString();
 }
 internal void RetireCaptureMarker(byte[] owner){
  if(owner==null||owner.Length!=17||owner[0]!=2||!Load("capture").SequenceEqual(owner))
   throw new InvalidDataException("CAPTURE_OWNER");
  if(!File.Exists(FileFor("complete"))||File.Exists(FileFor("interrupted")))
   throw new InvalidDataException("INCOMPLETE");
  File.Delete(FileFor("capture"));
 }
 internal FileStream CaptureLease(){
  return new FileStream(FileFor("capture"),FileMode.Open,FileAccess.Read,FileShare.None);
 }
 internal FileStream RecognitionLease(){
  return new FileStream(FileFor("source"),FileMode.Open,FileAccess.Read,FileShare.None);
 }
 internal void RequireUncommitted(string stage){
  if(File.Exists(FileFor(stage))||Directory.EnumerateFiles(folder,stage+".dpapi.*.partial").Any())throw new IOException("STAGE_EXISTS");
 }
 public byte[] Load(string name){
  
  return Unseal(FileFor(name),Purpose(name));
 }
 public void Save(string name,byte[] bytes){
  
  if(bytes==null||bytes.Length==0||bytes.Length>900000)throw new InvalidDataException("SIZE");
  string dest=FileFor(name);
  if(File.Exists(dest))throw new IOException("EXISTS");
  string tmp=dest+"."+Guid.NewGuid().ToString("N")+".partial";
  var buf=ProtectedData.Protect(bytes,Purpose(name),DataProtectionScope.CurrentUser);
  using(var s=new FileStream(tmp,FileMode.CreateNew,FileAccess.Write,FileShare.None)){
   s.Write(buf,0,buf.Length);s.Flush(true);
  }
  var verify=Unseal(tmp,Purpose(name));
  try{if(!bytes.SequenceEqual(verify))throw new InvalidDataException("VERIFY");}
  finally{Array.Clear(verify,0,verify.Length);}
  
  File.Move(tmp,dest);
 }
 public string SaveText(string kind,string text){
  if(kind!="spare"&&kind!="draft"&&kind!="record")throw new InvalidOperationException("EXPORT_DISABLED");
  string name=kind+"-"+Guid.NewGuid().ToString("N");
  byte[] bytes=Encoding.UTF8.GetBytes(text);
  try{Save(name,bytes);return name;}
  finally{Array.Clear(bytes,0,bytes.Length);}
 }
 public string ReadText(string name){
  var bytes=Load(name);
  try{return new UTF8Encoding(false,true).GetString(bytes);}
  finally{Array.Clear(bytes,0,bytes.Length);}
 }
 public static void Probe(){
  
  byte[] test=Guid.NewGuid().ToByteArray(),tag=Guid.NewGuid().ToByteArray();
  byte[] protectedBytes=ProtectedData.Protect(test,tag,DataProtectionScope.CurrentUser);
  if(!test.SequenceEqual(ProtectedData.Unprotect(protectedBytes,tag,DataProtectionScope.CurrentUser)))throw new CryptographicException();
 }
}
