using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;

namespace PCMonitor {
 public static class UpdateApply {
  static object Invoke(object target,string method,params object[] args){return target.GetType().InvokeMember(method,BindingFlags.InvokeMethod,null,target,args);}
  public static bool SensorsTaskExists() {
   object scheduler=null,folder=null,task=null;
   try {
    scheduler=Activator.CreateInstance(Type.GetTypeFromProgID("Schedule.Service"));Invoke(scheduler,"Connect");folder=Invoke(scheduler,"GetFolder","\\");
    try{task=Invoke(folder,"GetTask","PCMonitor Hardware Sensors");return true;}
    catch(TargetInvocationException ex){var inner=ex.InnerException as COMException;if(inner!=null&&inner.ErrorCode==unchecked((int)0x80070002))return false;throw;}
    catch(COMException ex){if(ex.ErrorCode==unchecked((int)0x80070002))return false;throw;}
   }finally{foreach(object item in new[]{task,folder,scheduler})if(item!=null&&Marshal.IsComObject(item))Marshal.FinalReleaseComObject(item);}
  }
  public static void ValidatePlan(UpdatePlan p,string planPath) {
   if(p==null||p.user_sid!=AppUpdates.CurrentSid())throw new InvalidDataException("A atualização pertence a outra conta.");
   DateTime stamp;if(!DateTime.TryParse(p.created_utc,null,System.Globalization.DateTimeStyles.RoundtripKind,out stamp)||Math.Abs((DateTime.UtcNow-stamp.ToUniversalTime()).TotalMinutes)>60)throw new InvalidDataException("A solicitação de atualização expirou.");
   AppUpdates.ParseVersion(p.version);
   if(!AppUpdates.Inside(planPath,Path.Combine(p.data_root,"updates"))||!AppUpdates.Inside(p.zip_path,Path.GetDirectoryName(planPath))||!AppUpdates.Inside(p.package_root,Path.GetDirectoryName(planPath)))throw new InvalidDataException("Preparação fora da pasta de atualização.");
   string install=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"Programs","PCMonitor");
   if(String.IsNullOrEmpty(p.test_root)){if(!AppUpdates.Inside(p.target_root,install)||!AppUpdates.Inside(p.data_root,Environment.GetFolderPath(Environment.SpecialFolder.UserProfile)))throw new InvalidDataException("Destino fora das pastas do usuário.");}
   else if(!AppUpdates.Inside(p.target_root,p.test_root)||!AppUpdates.Inside(p.data_root,p.test_root))throw new InvalidDataException("O teste deve usar uma pasta isolada.");
   if(Path.GetFileName(p.old_executable)!="PCMonitor.exe"||!File.Exists(p.old_executable)||AppUpdates.Inside(p.target_root,p.data_root)||AppUpdates.Inside(p.data_root,p.target_root)||p.target_root.Equals(p.data_root,StringComparison.OrdinalIgnoreCase))throw new InvalidDataException("Caminhos de instalação inválidos.");
   AppUpdates.NoReparse(p.target_root);AppUpdates.NoReparse(p.data_root);
   if(AppUpdates.HashFile(p.zip_path)!=p.sha256)throw new InvalidDataException("O pacote foi alterado após o download.");
   AppUpdates.ValidatePackage(p.package_root,p.version);
   if(Directory.Exists(p.target_root))throw new IOException("A pasta da nova versão já existe; tente novamente.");
   using(var process=Process.GetProcessById(p.old_pid))if(!String.Equals(process.MainModule.FileName,p.old_executable,StringComparison.OrdinalIgnoreCase)||process.StartTime.ToUniversalTime().ToString("o")!=p.old_started_utc)throw new InvalidDataException("O processo original não corresponde à solicitação.");
  }
  static void Sensors(string workerFolder,string plan,bool rollback) {
   string powershell=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.System),"WindowsPowerShell","v1.0","powershell.exe");
   var start=new ProcessStartInfo(powershell,"-NoProfile -ExecutionPolicy RemoteSigned -File "+AppUpdates.Quote(Path.Combine(workerFolder,"Update-Sensors.ps1"))+" -PlanPath "+AppUpdates.Quote(plan)+(rollback?" -Rollback":"")){UseShellExecute=true,Verb="runas",WindowStyle=ProcessWindowStyle.Hidden};
   using(var process=Process.Start(start)){if(!process.WaitForExit(120000))throw new TimeoutException("A configuração dos sensores não terminou a tempo.");if(process.ExitCode!=0)throw new IOException("Não foi possível atualizar o coletor de sensores. A versão anterior foi preservada.");}
  }
  static string ReplacePath(string text,string oldPath,string newPath) {
   return text.Replace("'"+oldPath+"'","'"+newPath+"'").Replace("\""+oldPath.Replace("\\","\\\\")+"\"","\""+newPath.Replace("\\","\\\\")+"\"");
  }
  public static string RetargetMcp(string text,string oldExe,string newExe){return ReplacePath(text,Path.Combine(Path.GetDirectoryName(oldExe),"PCMonitor.Mcp.exe"),Path.Combine(Path.GetDirectoryName(newExe),"PCMonitor.Mcp.exe"));}
  static bool Healthy(string data,string version,int seconds) {
   DateTime end=DateTime.UtcNow.AddSeconds(seconds);
   while(DateTime.UtcNow<end){try{var status=BridgeClient.Call(data,"status",new{}) as Dictionary<string,object>;if(status!=null&&Json.Text(status,"version")==version&&Json.Get(status,"last_sample_utc")!=null)return true;}catch{}Thread.Sleep(400);}return false;
  }
  static Process StartApp(string executable,string data){return Process.Start(new ProcessStartInfo(executable,"--tray --updated --data-dir "+AppUpdates.Quote(data)){UseShellExecute=false,CreateNoWindow=true,WindowStyle=ProcessWindowStyle.Hidden,WorkingDirectory=Path.GetDirectoryName(executable)});}
  static bool OriginalAlive(UpdatePlan plan){try{using(var process=Process.GetProcessById(plan.old_pid))return !process.HasExited&&process.StartTime.ToUniversalTime().ToString("o")==plan.old_started_utc;}catch(ArgumentException){return false;}}
  public static int Run(string planPath) {
   UpdatePlan plan=null;string startup=null,clientFile=null,clientBefore=null;bool validated=false,startupChanged=false,clientChanged=false,sensorsChanged=false,oldClosed=false,shutdownRequested=false;Process next=null;
   try {
    if(new FileInfo(planPath).Length>64*1024)throw new InvalidDataException("Solicitação excede o tamanho permitido.");
    plan=Json.Serializer().Deserialize<UpdatePlan>(File.ReadAllText(planPath));ValidatePlan(plan,planPath);validated=true;
    AppUpdates.WriteResult(plan,"installing","Preparando a nova versão…");
    AppUpdates.Extract(plan.zip_path,plan.target_root,plan.sha256,plan.version,true);
    string nextExe=Path.Combine(plan.target_root,"PCMonitor.exe");
    if(plan.sensors_task&&String.IsNullOrEmpty(plan.test_root)){
     if(!File.Exists(Path.Combine(plan.target_root,"sensors","PCMonitor.Sensors.exe")))throw new IOException("O pacote não contém o coletor de sensores.");
     // The elevated helper only changes the existing task owned by this user.
     Sensors(Path.GetDirectoryName(planPath),planPath,false);sensorsChanged=true;
    }
    if(String.IsNullOrEmpty(plan.test_root)) {
     startup=Startup.Current();string quoted="\""+plan.old_executable+"\"";
     if(startup!=null&&startup.StartsWith(quoted,StringComparison.OrdinalIgnoreCase)){using(var key=Microsoft.Win32.Registry.CurrentUser.CreateSubKey(@"Software\Microsoft\Windows\CurrentVersion\Run"))key.SetValue("PCMonitor","\""+nextExe+"\""+startup.Substring(quoted.Length));startupChanged=true;}
     clientFile=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),".codex","config.toml");
     if(File.Exists(clientFile)&&new FileInfo(clientFile).Length<2*1024*1024){clientBefore=File.ReadAllText(clientFile);string after=RetargetMcp(clientBefore,plan.old_executable,nextExe);if(after!=clientBefore){File.WriteAllText(Path.Combine(Path.GetDirectoryName(planPath),"mcp-config-before.toml"),clientBefore,new UTF8Encoding(false));clientChanged=true;AppUpdates.WriteAtomic(clientFile,after);}}
    }
    AppUpdates.WriteResult(plan,"installing","Reiniciando o PC Monitor…");
    shutdownRequested=true;BridgeClient.Call(plan.data_root,"shutdown",new{});
    if(OriginalAlive(plan))try{using(var old=Process.GetProcessById(plan.old_pid))if(old.StartTime.ToUniversalTime().ToString("o")==plan.old_started_utc&&!old.WaitForExit(20000))throw new TimeoutException("O PC Monitor não encerrou a tempo.");}catch(ArgumentException){}
    oldClosed=true;next=StartApp(nextExe,plan.data_root);
    if(!Healthy(plan.data_root,plan.version,20))throw new IOException("A nova versão não iniciou corretamente.");
    AppUpdates.WriteResult(plan,"installed","Atualizado para "+plan.version+". Reabra o cliente MCP para carregar a nova versão da integração.");
    AppUpdates.WriteAtomic(Path.Combine(plan.data_root,"updates","current-install.json"),Json.Write(new ActiveInstall{version=plan.version,executable=nextExe,sha256=AppUpdates.HashFile(nextExe),user_sid=plan.user_sid}));
    if(plan.reopen_window)try{BridgeClient.Call(plan.data_root,"open",new{});}catch{}
    return 0;
   }catch(Exception ex) {
    string message=Util.Clean(ex.Message);
    if(plan!=null&&validated) {
     if(shutdownRequested&&!oldClosed)try{oldClosed=!OriginalAlive(plan);}catch{}
     if(next!=null){try{if(!next.HasExited)next.Kill();}catch{}}
     if(clientChanged)try{AppUpdates.WriteAtomic(clientFile,clientBefore);}catch(Exception restore){message+=" · Falha ao restaurar configuração MCP: "+Util.Clean(restore.Message);}
     if(startupChanged)try{using(var key=Microsoft.Win32.Registry.CurrentUser.CreateSubKey(@"Software\Microsoft\Windows\CurrentVersion\Run"))key.SetValue("PCMonitor",startup);}catch(Exception restore){message+=" · Falha ao restaurar início automático: "+Util.Clean(restore.Message);}
     if(sensorsChanged)try{Sensors(Path.GetDirectoryName(planPath),planPath,true);}catch(Exception restore){message+=" · Confira o coletor de sensores: "+Util.Clean(restore.Message);}
     if(oldClosed)try{StartApp(plan.old_executable,plan.data_root);Healthy(plan.data_root,AppUpdates.VersionText(AppUpdates.ParseVersion(FileVersionInfo.GetVersionInfo(plan.old_executable).FileVersion)),20);}catch(Exception restore){message+=" · Abra a versão anterior manualmente: "+Util.Clean(restore.Message);}
     try{AppUpdates.WriteResult(plan,oldClosed?"rolled_back":"error",message);}catch{}
    }return 1;
   }finally{if(next!=null)next.Dispose();}
  }
 }
}
