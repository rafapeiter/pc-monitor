using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Net;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Security.Principal;
using System.Text;
using System.Text.RegularExpressions;

namespace PCMonitor {
 public class UpdateRelease {
  public string version,asset_name,download_url,sha256,release_url;
  public long asset_size;
 }
 public class UpdatePlan {
  public string version,package_root,zip_path,sha256,old_executable,old_started_utc,data_root,target_root,created_utc,user_sid,test_root;
  public int old_pid;
  public bool reopen_window,sensors_task;
 }
 public class UpdateResult {public string status,message,version,updated_utc;}
 public class ActiveInstall {public string version,executable,sha256,user_sid;}
 public static class AppUpdates {
  public const string Repository="rafapeiter/pc-monitor";
  public const string RepositoryUrl="https://github.com/"+Repository;
  public const string LatestUrl="https://api.github.com/repos/"+Repository+"/releases/latest";
  public const long MaxDownloadBytes=100L*1024*1024;
  public const long MaxExtractedBytes=250L*1024*1024;
  public static Version ParseVersion(string text) {
   if(!Regex.IsMatch(text??"",@"^v?\d{1,5}\.\d{1,5}\.\d{1,5}(\.\d{1,5})?$"))throw new InvalidDataException("A versão publicada tem um formato não suportado.");
   Version v;if(!Version.TryParse(text.TrimStart('v'),out v))throw new InvalidDataException("Versão inválida.");
   return new Version(v.Major,v.Minor,v.Build,Math.Max(0,v.Revision));
  }
  public static string VersionText(Version value){return value.Revision==0?value.ToString(3):value.ToString(4);}
  public static UpdateRelease ParseRelease(string json,string currentVersion) {
   var root=Json.Read(json);
   if(!(Json.Get(root,"draft") is bool)||!(Json.Get(root,"prerelease") is bool))throw new InvalidDataException("Metadados da release incompletos.");
   if(Object.Equals(Json.Get(root,"draft"),true)||Object.Equals(Json.Get(root,"prerelease"),true))return null;
   Version version=ParseVersion(Json.Text(root,"tag_name"));if(version<=ParseVersion(currentVersion))return null;
   string tag=Json.Text(root,"tag_name"),name="PCMonitor-v"+VersionText(version)+"-win-x64.zip";
   string releaseUrl=Json.Text(root,"html_url");
   if(releaseUrl!=RepositoryUrl+"/releases/tag/"+tag)throw new InvalidDataException("A release não pertence ao repositório oficial.");
   var assets=Json.Get(root,"assets") as object[];
   if(assets==null)throw new InvalidDataException("A release não contém arquivos para baixar.");
   var matches=assets.OfType<Dictionary<string,object>>().Where(x=>Json.Text(x,"name")==name).ToArray();
   if(matches.Length!=1)throw new InvalidDataException("O pacote Windows x64 da nova versão não está disponível.");
   var asset=matches[0];string url=Json.Text(asset,"browser_download_url"),digest=Json.Text(asset,"digest");
   if(url!=RepositoryUrl+"/releases/download/"+tag+"/"+name)throw new InvalidDataException("Endereço de download inesperado.");
   if(!Regex.IsMatch(digest,@"^sha256:[0-9a-fA-F]{64}$"))throw new InvalidDataException("A release não informa um SHA256 válido; atualização interrompida.");
   long size;try{size=Convert.ToInt64(Json.Get(asset,"size"),Util.Inv);}catch{throw new InvalidDataException("Tamanho do pacote inválido.");}
   if(size<=0||size>MaxDownloadBytes)throw new InvalidDataException("O pacote excede o limite de tamanho permitido.");
   return new UpdateRelease{version=VersionText(version),asset_name=name,download_url=url,sha256=digest.Substring(7).ToLowerInvariant(),asset_size=size,release_url=releaseUrl};
  }
  static bool TrustedHost(Uri uri) {
   return uri.Scheme=="https"&&uri.Port==443&&String.IsNullOrEmpty(uri.UserInfo)&&new[]{"api.github.com","github.com","release-assets.githubusercontent.com","objects.githubusercontent.com"}.Contains(uri.Host.ToLowerInvariant());
  }
  static HttpWebResponse Request(string url) {
   // The Framework compiler targets CLR 4.0; opt in to GitHub's TLS 1.2 requirement.
   ServicePointManager.SecurityProtocol=SecurityProtocolType.Tls12;
   Uri current=new Uri(url);
   for(int i=0;i<6;i++) {
    if(!TrustedHost(current))throw new InvalidDataException("O download tentou acessar um endereço não autorizado.");
    var request=(HttpWebRequest)WebRequest.Create(current);request.UserAgent="PCMonitor/"+BuildInfo.Version;request.Accept="application/vnd.github+json";
    request.AllowAutoRedirect=false;request.Timeout=15000;request.ReadWriteTimeout=15000;request.AutomaticDecompression=DecompressionMethods.GZip|DecompressionMethods.Deflate;
    if(current.Host=="api.github.com")request.Headers["X-GitHub-Api-Version"]="2022-11-28";
    var response=(HttpWebResponse)request.GetResponse();
    if((int)response.StatusCode>=300&&(int)response.StatusCode<400){string location=response.Headers["Location"];response.Dispose();if(String.IsNullOrEmpty(location))throw new IOException("Redirecionamento sem destino.");current=new Uri(current,location);continue;}
    return response;
   }throw new IOException("Número excessivo de redirecionamentos.");
  }
  public static UpdateRelease Check(string currentVersion) {
   using(var response=Request(LatestUrl))using(var stream=response.GetResponseStream())using(var output=new MemoryStream()) {
    CopyLimited(stream,output,1024*1024,null,-1);return ParseRelease(Encoding.UTF8.GetString(output.ToArray()),currentVersion);
   }
  }
  static void CopyLimited(Stream input,Stream output,long limit,Action<int> progress,long expected) {
   byte[] buffer=new byte[81920];long total=0;int count,last=-1;
   while((count=input.Read(buffer,0,buffer.Length))>0){total+=count;if(total>limit||(expected>=0&&total>expected))throw new InvalidDataException("O arquivo excedeu o tamanho permitido.");output.Write(buffer,0,count);int percent=expected>0?(int)Math.Min(100,total*100/expected):0;if(progress!=null&&percent!=last){last=percent;progress(percent);}}
   if(expected>=0&&total!=expected)throw new InvalidDataException("O download ficou incompleto ou tem tamanho inesperado.");
  }
  public static string HashFile(string file){using(var input=File.OpenRead(file))using(var sha=SHA256.Create())return BitConverter.ToString(sha.ComputeHash(input)).Replace("-","").ToLowerInvariant();}
  public static void Download(UpdateRelease release,string path,Action<int> progress) {
   string partial=path+".part";bool created=false;
   try {
    using(var response=Request(release.download_url))using(var input=response.GetResponseStream())using(var output=new FileStream(partial,FileMode.CreateNew,FileAccess.Write,FileShare.None)){created=true;CopyLimited(input,output,release.asset_size,progress,release.asset_size);}
    if(HashFile(partial)!=release.sha256)throw new InvalidDataException("O SHA256 do download não confere; o arquivo não será instalado.");
    File.Move(partial,path);
   }finally{try{if(created&&File.Exists(partial))File.Delete(partial);}catch{}}
  }
  public static bool Inside(string path,string root){return Path.GetFullPath(path).StartsWith(Path.GetFullPath(root).TrimEnd(Path.DirectorySeparatorChar)+Path.DirectorySeparatorChar,StringComparison.OrdinalIgnoreCase);}
  public static void NoReparse(string path){for(var item=new DirectoryInfo(Path.GetFullPath(path));item!=null;item=item.Parent)if(item.Exists&&(item.Attributes&FileAttributes.ReparsePoint)!=0)throw new IOException("A pasta de atualização não pode passar por links ou junções.");}
  public static string EntryPath(string root,string name) {
   string value=(name??"").Replace('\\','/');
   if(value.StartsWith("/")||value.Contains(":"))throw new InvalidDataException("Caminho absoluto ou alternativo no ZIP.");
   string[] parts=value.TrimEnd('/').Split('/');
   if(parts.Length==0||parts.Any(p=>String.IsNullOrEmpty(p)||p=="."||p==".."||p.EndsWith(".")||p.EndsWith(" ")||p.IndexOfAny(Path.GetInvalidFileNameChars())>=0||Regex.IsMatch(p,@"^(CON|PRN|AUX|NUL|COM[1-9]|LPT[1-9])(\.|$)",RegexOptions.IgnoreCase)))throw new InvalidDataException("O ZIP contém um caminho inválido.");
   string path=Path.GetFullPath(Path.Combine(root,String.Join(Path.DirectorySeparatorChar.ToString(),parts)));
   if(!Inside(path,root))throw new InvalidDataException("O ZIP tentou gravar fora da pasta de atualização.");
   return path;
  }
  public static string Extract(string zip,string destination,string expectedHash,string version,bool flatten=false) {
   NoReparse(destination);
   if(Directory.Exists(destination)&&Directory.EnumerateFileSystemEntries(destination).Any())throw new IOException("A pasta de preparação já contém arquivos.");
   using(var input=new FileStream(zip,FileMode.Open,FileAccess.Read,FileShare.Read)) {
    using(var sha=SHA256.Create())if(BitConverter.ToString(sha.ComputeHash(input)).Replace("-","").ToLowerInvariant()!=expectedHash)throw new InvalidDataException("O pacote foi alterado após a verificação.");input.Position=0;
    using(var archive=new ZipArchive(input,ZipArchiveMode.Read,true)) {
     if(archive.Entries.Count==0||archive.Entries.Count>4000)throw new InvalidDataException("Quantidade inesperada de arquivos no ZIP.");
     string wrapper="PCMonitor-v"+version+"/";
     bool wrapped=archive.Entries.Any(e=>e.FullName.Replace('\\','/').Equals(wrapper+"PCMonitor.exe",StringComparison.OrdinalIgnoreCase));
     Func<string,string> map=name=>{string normalized=name.Replace('\\','/');if(!flatten||!wrapped)return normalized;if(normalized.Equals(wrapper,StringComparison.OrdinalIgnoreCase))return null;if(!normalized.StartsWith(wrapper,StringComparison.OrdinalIgnoreCase))throw new InvalidDataException("Arquivo fora da pasta esperada do pacote.");return normalized.Substring(wrapper.Length);};
     long total=0;var paths=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
     foreach(var entry in archive.Entries) {
      if((entry.ExternalAttributes&0x400)!=0||((entry.ExternalAttributes>>16)&0xf000)==0xa000)throw new InvalidDataException("Links não são permitidos no pacote.");
      string mapped=map(entry.FullName);if(mapped==null)continue;
      string path=EntryPath(destination,mapped);
      if(!paths.Add(path))throw new InvalidDataException("Caminho duplicado no ZIP.");
      string file=Path.GetFileName(path);
      if(new[]{"settings.json","system.json","sensors-current.json","config.toml","current-install.json","last-update.json"}.Contains(file.ToLowerInvariant())||entry.FullName.Replace('\\','/').Split('/').Any(p=>p.Equals("logs",StringComparison.OrdinalIgnoreCase)))throw new InvalidDataException("O pacote contém dados locais e não será instalado.");
      total+=entry.Length;if(entry.Length>100L*1024*1024||total>MaxExtractedBytes)throw new InvalidDataException("O ZIP extraído excede o tamanho permitido.");
     }
     Directory.CreateDirectory(destination);
     foreach(var entry in archive.Entries) {
      string mapped=map(entry.FullName);if(mapped==null)continue;
      string path=EntryPath(destination,mapped);
      if(entry.FullName.EndsWith("/")||entry.FullName.EndsWith("\\")){Directory.CreateDirectory(path);continue;}
      Directory.CreateDirectory(Path.GetDirectoryName(path));using(var from=entry.Open())using(var to=new FileStream(path,FileMode.CreateNew,FileAccess.Write,FileShare.None))CopyLimited(from,to,100L*1024*1024,null,entry.Length);
     }
    }
   }
   string package=flatten||File.Exists(Path.Combine(destination,"PCMonitor.exe"))?destination:Path.Combine(destination,"PCMonitor-v"+version);
   ValidatePackage(package,version);return package;
  }
  public static void ValidatePackage(string package,string version) {
   foreach(string name in new[]{"PCMonitor.exe","PCMonitor.exe.config","PCMonitor.Core.dll","PCMonitor.Mcp.exe","PCMonitor.Mcp.exe.config","ModernWpf.dll","ModernWpf.Controls.dll","Dashboard.xaml"})if(!File.Exists(Path.Combine(package,name)))throw new InvalidDataException("Arquivo necessário ausente: "+name);
   if(ParseVersion(FileVersionInfo.GetVersionInfo(Path.Combine(package,"PCMonitor.exe")).FileVersion)!=ParseVersion(version))throw new InvalidDataException("A versão do executável não corresponde à release.");
  }
  public static string Quote(string arg){var value=new StringBuilder("\"");int slashes=0;foreach(char c in arg){if(c=='\\'){slashes++;continue;}if(c=='"'){value.Append('\\',slashes*2+1).Append(c);}else value.Append('\\',slashes).Append(c);slashes=0;}return value.Append('\\',slashes*2).Append('"').ToString();}
  public static string ResultPath(UpdatePlan plan){return Path.Combine(plan.data_root,"updates","last-update.json");}
  public static void WriteAtomic(string path,string text){Directory.CreateDirectory(Path.GetDirectoryName(path));string temporary=path+"."+Guid.NewGuid().ToString("N")+".tmp";try{File.WriteAllText(temporary,text,new UTF8Encoding(false));if(File.Exists(path))File.Replace(temporary,path,null);else File.Move(temporary,path);}finally{try{if(File.Exists(temporary))File.Delete(temporary);}catch{}}}
  public static void WriteResult(UpdatePlan plan,string state,string message){WriteAtomic(ResultPath(plan),Json.Write(new UpdateResult{status=state,message=Util.Clean(message),version=plan.version,updated_utc=Util.Utc()}));}
  public static string ValidForward(ActiveInstall active,string currentVersion,string installRoot){
   if(active==null||active.user_sid!=CurrentSid()||ParseVersion(active.version)<=ParseVersion(currentVersion))return null;
   if(Path.GetFileName(active.executable)!="PCMonitor.exe"||!Inside(active.executable,installRoot)||!Regex.IsMatch(active.sha256??"",@"^[a-f0-9]{64}$"))return null;
   NoReparse(Path.GetDirectoryName(active.executable));
   if(!File.Exists(active.executable)||HashFile(active.executable)!=active.sha256||ParseVersion(FileVersionInfo.GetVersionInfo(active.executable).FileVersion)!=ParseVersion(active.version))return null;
   return active.executable;
  }
  public static bool ForwardIfNeeded(string dataRoot,string[] args){
   try{
    string marker=Path.Combine(dataRoot,"updates","current-install.json");if(!File.Exists(marker)||new FileInfo(marker).Length>16384)return false;
    var active=Json.Serializer().Deserialize<ActiveInstall>(File.ReadAllText(marker));
    string executable=ValidForward(active,BuildInfo.Version,Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"Programs","PCMonitor"));if(executable==null)return false;
    var forwarded=args.ToList();int at=forwarded.IndexOf("--data-dir");if(at>=0&&at+1<forwarded.Count)forwarded[at+1]=dataRoot;else{forwarded.Add("--data-dir");forwarded.Add(dataRoot);}
    Process.Start(new ProcessStartInfo(executable,String.Join(" ",forwarded.Select(Quote))){UseShellExecute=false,CreateNoWindow=true,WorkingDirectory=Path.GetDirectoryName(executable)});return true;
   }catch{return false;}
  }
  public static string CurrentSid(){return WindowsIdentity.GetCurrent().User.Value;}
 }
}
