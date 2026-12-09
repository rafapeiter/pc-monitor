using System;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using ModernWpf.Controls;
using WF=System.Windows.Forms;

namespace PCMonitor {
 public sealed partial class Dashboard {
  UpdateRelease availableUpdate;bool checkingUpdate,applyingUpdate;
  System.Threading.Timer updateTimer;
  WF.ToolStripMenuItem updateMenu;
  Icon normalUpdateIcon,badgedUpdateIcon;
  [System.Runtime.InteropServices.DllImport("user32.dll")]static extern bool DestroyIcon(IntPtr icon);
  void InitializeUpdates() {
   Set("UpdateVersionText","Versão instalada: "+BuildInfo.Version);
   Set("UpdateRepositoryText","Fonte: "+AppUpdates.Repository);
   Get<ToggleSwitch>("AutoUpdateToggle").IsOn=engine.Config.check_updates;
   Get<ToggleSwitch>("AutoUpdateToggle").Toggled+=(s,e)=>{engine.Config.check_updates=Get<ToggleSwitch>("AutoUpdateToggle").IsOn;engine.Config.Save(engine.DataRoot);if(engine.Config.check_updates&&!preview)CheckUpdates(false);};
   Get<Button>("UpdateButton").Click+=(s,e)=>ShowUpdate();
   Get<Button>("InstallUpdateButton").Click+=(s,e)=>ShowUpdate();
   Get<Button>("CheckUpdatesButton").Click+=(s,e)=>CheckUpdates(true);
   Get<Button>("UpdateRepositoryButton").Click+=(s,e)=>Process.Start(new ProcessStartInfo(AppUpdates.RepositoryUrl+"/releases"){UseShellExecute=true});
   normalUpdateIcon=(Icon)tray.Icon.Clone();
   updateMenu=new WF.ToolStripMenuItem("Verificar atualizações",null,(s,e)=>Dispatcher.BeginInvoke(new Action(()=>{if(availableUpdate!=null)ShowUpdate();else CheckUpdates(true);})));tray.ContextMenuStrip.Items.Insert(0,updateMenu);
   Set("UpdateStatusText","A verificação automática consulta apenas as releases públicas do repositório oficial.");
   string last=Path.Combine(engine.DataRoot,"updates","last-update.json");
   try{if(File.Exists(last)&&new FileInfo(last).Length<65536){var result=Json.Serializer().Deserialize<UpdateResult>(File.ReadAllText(last));if(result!=null&&(result.status=="rolled_back"||result.status=="error"))Set("UpdateStatusText","A última atualização não foi concluída: "+Util.Clean(result.message));}}catch{}
   RefreshUpdateControls();
   if(!preview)updateTimer=new System.Threading.Timer(s=>{try{Dispatcher.BeginInvoke(new Action(()=>{if(!closed&&engine.Config.check_updates)CheckUpdates(false);}));}catch{}},null,TimeSpan.FromSeconds(8),TimeSpan.FromHours(6));
  }
  void RefreshUpdateControls() {
   bool visible=availableUpdate!=null||applyingUpdate;
   Get<Button>("UpdateButton").Visibility=visible?Visibility.Visible:Visibility.Collapsed;
   Get<Button>("UpdateButton").ToolTip=applyingUpdate?"Atualização em andamento":availableUpdate==null?"Atualizações":"Nova versão "+availableUpdate.version+" disponível. Baixar e atualizar.";
   Get<Button>("InstallUpdateButton").Visibility=availableUpdate!=null?Visibility.Visible:Visibility.Collapsed;
   Get<Button>("InstallUpdateButton").IsEnabled=!applyingUpdate&&!checkingUpdate;
   Get<Button>("CheckUpdatesButton").IsEnabled=!applyingUpdate&&!checkingUpdate;
   if(updateMenu!=null){updateMenu.Text=availableUpdate==null?"Verificar atualizações":"Atualização "+availableUpdate.version+" disponível";updateMenu.Enabled=!applyingUpdate&&!checkingUpdate;}
   if(normalUpdateIcon!=null){
    if(visible&&badgedUpdateIcon==null){using(var bitmap=normalUpdateIcon.ToBitmap()){using(var drawing=Graphics.FromImage(bitmap)){int size=Math.Max(7,bitmap.Width/3);drawing.FillEllipse(Brushes.LimeGreen,bitmap.Width-size,0,size,size);}IntPtr handle=bitmap.GetHicon();try{using(var temporary=System.Drawing.Icon.FromHandle(handle))badgedUpdateIcon=(Icon)temporary.Clone();}finally{DestroyIcon(handle);}}}
    tray.Icon=visible?badgedUpdateIcon:normalUpdateIcon;
   }
  }
  async void CheckUpdates(bool manual) {
   if(closed||checkingUpdate||applyingUpdate)return;
   checkingUpdate=true;Set("UpdateStatusText","Verificando atualizações no GitHub…");RefreshUpdateControls();
   if(manual){ShowPanel();navigation.SelectedItem=Get<NavigationViewItem>("NavSettings");}
   try {
    availableUpdate=await Task.Run(()=>AppUpdates.Check(BuildInfo.Version));
    Set("UpdateStatusText",availableUpdate==null?"Nenhuma atualização disponível para a versão "+BuildInfo.Version+". Verificado às "+DateTime.Now.ToString("HH:mm")+".":"Nova versão "+availableUpdate.version+" disponível. O download será verificado antes da instalação.");
   }catch(Exception ex){Set("UpdateStatusText","Não foi possível consultar o GitHub agora. Tente novamente mais tarde.");System.Diagnostics.Debug.WriteLine(Util.Clean(ex.Message));}
   finally{checkingUpdate=false;if(!closed)RefreshUpdateControls();}
  }
  ContentDialog CreateUpdateDialog() {
   var description=new TextBlock{Text="A versão "+availableUpdate.version+" está disponível no GitHub. Ao baixar, o PC Monitor verifica o pacote, instala a nova versão e abre novamente. Seus registros e preferências são preservados. Se os sensores estiverem configurados, o Windows solicitará permissão para atualizar o coletor.",TextWrapping=TextWrapping.Wrap,MaxWidth=440};
   var dialog=new ContentDialog{Title="Atualização disponível",Content=description,PrimaryButtonText="Baixar e atualizar",CloseButtonText="Agora não",DefaultButton=ContentDialogButton.Primary};StyleDialog(dialog);return dialog;
  }
  void PreviewUpdates(){if(!preview)return;availableUpdate=new UpdateRelease{version="2.3.0"};Set("UpdateStatusText","Nova versão 2.3.0 disponível. O download será verificado antes da instalação.");RefreshUpdateControls();}
  async void ShowUpdate() {
   if(closed)return;
   if(applyingUpdate){ShowPanel();navigation.SelectedItem=Get<NavigationViewItem>("NavSettings");return;}
   if(availableUpdate==null){CheckUpdates(true);return;}
   ShowPanel();
   var dialog=CreateUpdateDialog();
   try{if(await dialog.ShowAsync()==ContentDialogResult.Primary)await DownloadUpdate();}catch(Exception ex){Set("UpdateStatusText","Não foi possível atualizar: "+Util.Clean(ex.Message));}
  }
  async Task DownloadUpdate() {
   if(applyingUpdate)return;
   applyingUpdate=true;RefreshUpdateControls();
   try {
    var release=await Task.Run(()=>AppUpdates.Check(BuildInfo.Version));
    if(release==null){availableUpdate=null;Set("UpdateStatusText","A versão disponível mudou; não há atualização aplicável agora.");return;}
    availableUpdate=release;
    string cache=Path.Combine(engine.DataRoot,"updates",release.version+"-"+Guid.NewGuid().ToString("N"));AppUpdates.NoReparse(cache);Directory.CreateDirectory(cache);
    string zip=Path.Combine(cache,release.asset_name);
    Set("UpdateStatusText","Baixando versão "+release.version+"…");
    await Task.Run(()=>AppUpdates.Download(release,zip,percent=>{try{Dispatcher.BeginInvoke(new Action(()=>{if(!closed)Set("UpdateStatusText","Baixando versão "+release.version+": "+percent+"%" );}));}catch{}}));
    Set("UpdateStatusText","Verificando e preparando a atualização…");
    string package=await Task.Run(()=>AppUpdates.Extract(zip,Path.Combine(cache,"package"),release.sha256,release.version));
    foreach(string name in new[]{"PCMonitor.Update.exe","PCMonitor.Update.exe.config","PCMonitor.Core.dll","Update-Sensors.ps1"})File.Copy(Path.Combine(AppDomain.CurrentDomain.BaseDirectory,name),Path.Combine(cache,name),false);
    bool sensors=await Task.Run(()=>UpdateApply.SensorsTaskExists());
    UpdatePlan plan;using(var process=Process.GetCurrentProcess())plan=new UpdatePlan{version=release.version,package_root=package,zip_path=zip,sha256=release.sha256,old_executable=Executable(),old_pid=process.Id,old_started_utc=process.StartTime.ToUniversalTime().ToString("o"),data_root=engine.DataRoot,target_root=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"Programs","PCMonitor",release.version+"-"+Guid.NewGuid().ToString("N").Substring(0,8)),created_utc=Util.Utc(),user_sid=AppUpdates.CurrentSid(),reopen_window=IsVisible,sensors_task=sensors};
    string planPath=Path.Combine(cache,"plan.json");File.WriteAllText(planPath,Json.Write(plan),new System.Text.UTF8Encoding(false));
    engine.Mark("application_update_requested","info","Atualização para "+release.version+" solicitada pelo usuário",new{version=release.version,repository=AppUpdates.Repository});
    Set("UpdateStatusText",sensors?"Preparando instalação. Confirme a permissão do Windows para o coletor de sensores.":"Instalando e reiniciando o PC Monitor…");
    using(var worker=Process.Start(new ProcessStartInfo(Path.Combine(cache,"PCMonitor.Update.exe"),"--plan "+AppUpdates.Quote(planPath)){UseShellExecute=false,CreateNoWindow=true,WindowStyle=ProcessWindowStyle.Hidden,WorkingDirectory=cache})) {
     await Task.Run(()=>worker.WaitForExit());
     if(!closed&&worker.ExitCode!=0){string result=AppUpdates.ResultPath(plan);var status=File.Exists(result)?Json.Serializer().Deserialize<UpdateResult>(File.ReadAllText(result)):null;Set("UpdateStatusText",status==null?"A atualização não pôde ser aplicada. A versão atual foi preservada.":Util.Clean(status.message));}
    }
   }catch(Exception ex){Set("UpdateStatusText","A atualização não foi aplicada: "+Util.Clean(ex.Message));engine.Mark("application_update_failed","warning","Não foi possível preparar a atualização",new{error=Util.Clean(ex.Message)});}
   finally{applyingUpdate=false;if(!closed)RefreshUpdateControls();}
  }
  void CleanupUpdates(){if(updateTimer!=null)updateTimer.Dispose();if(badgedUpdateIcon!=null)badgedUpdateIcon.Dispose();if(normalUpdateIcon!=null)normalUpdateIcon.Dispose();}
 }
}
