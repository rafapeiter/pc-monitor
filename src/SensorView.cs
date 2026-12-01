using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Windows.Controls;
using ModernWpf.Controls;

namespace PCMonitor {
 public class SensorDisplayRow:INotifyPropertyChanged {
  public string Id{get;set;}public string Name{get;set;}public string Hardware{get;set;}
  string value;public string Value{get{return value;}set{if(this.value==value)return;this.value=value;if(PropertyChanged!=null)PropertyChanged(this,new PropertyChangedEventArgs("Value"));}}
  public event PropertyChangedEventHandler PropertyChanged;
 }
 public class FanSensorRow:SensorDisplayRow {
  bool watch;readonly Action<bool> changed;
  public FanSensorRow(bool initial,Action<bool> changed){watch=initial;this.changed=changed;}
  public bool Watch{get{return watch;}set{if(value==watch)return;watch=value;if(changed!=null)changed(value);}}
 }
 public sealed partial class Dashboard {
  readonly ObservableCollection<SensorDisplayRow> temperatureRows=new ObservableCollection<SensorDisplayRow>();
  readonly ObservableCollection<FanSensorRow> fanRows=new ObservableCollection<FanSensorRow>();
  void InitializeSensors() {
   Get<DataGrid>("TemperaturesGrid").ItemsSource=temperatureRows;Get<DataGrid>("FansGrid").ItemsSource=fanRows;
   Get<Button>("EnableSensorsButton").Click+=(sender,args)=>{
    try {
     string setup=Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"Install-Sensors.ps1");
     if(!File.Exists(setup))throw new FileNotFoundException("Extraia o pacote completo para configurar os sensores.");
     string powershell=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.System),"WindowsPowerShell","v1.0","powershell.exe");
     Process.Start(new ProcessStartInfo(powershell,"-NoProfile -ExecutionPolicy RemoteSigned -File \""+setup+"\" -InstallDriver -DataRoot \""+engine.DataRoot+"\""){UseShellExecute=true,Verb="runas",WindowStyle=ProcessWindowStyle.Hidden});
     Set("SensorSelectionText","Configuração solicitada. Confirme a permissão de administrador do Windows e aguarde a leitura.");
    }catch(Exception ex){Set("SensorSelectionText","Não foi possível configurar o coletor: "+Util.Clean(ex.Message));}
   };
   Get<ToggleSwitch>("SensorToggle").IsOn=engine.Config.collect_sensors;
   Get<ToggleSwitch>("SensorAlertToggle").IsOn=engine.Config.sensor_alerts;
   Get<NumberBox>("CpuTemperatureLimit").Value=engine.Config.cpu_temperature_limit_c;
   Get<NumberBox>("GpuTemperatureLimit").Value=engine.Config.gpu_temperature_limit_c;
   Get<NumberBox>("StorageTemperatureLimit").Value=engine.Config.storage_temperature_limit_c;
   Get<NumberBox>("SensorAlertDuration").Value=engine.Config.sensor_alert_seconds;
  }
  void SaveSensors() {
   double cpu=Get<NumberBox>("CpuTemperatureLimit").Value,gpu=Get<NumberBox>("GpuTemperatureLimit").Value,disk=Get<NumberBox>("StorageTemperatureLimit").Value,duration=Get<NumberBox>("SensorAlertDuration").Value;
   if(Double.IsNaN(cpu)||Double.IsNaN(gpu)||Double.IsNaN(disk)||Double.IsNaN(duration))throw new ArgumentException("Preencha os limites de temperatura e a duração do alerta.");
   engine.Config.collect_sensors=Get<ToggleSwitch>("SensorToggle").IsOn;
   engine.Config.sensor_alerts=Get<ToggleSwitch>("SensorAlertToggle").IsOn;
   engine.Config.cpu_temperature_limit_c=cpu;engine.Config.gpu_temperature_limit_c=gpu;engine.Config.storage_temperature_limit_c=disk;engine.Config.sensor_alert_seconds=(int)duration;
  }
  void WatchFan(string id,bool enabled) {
   var previous=engine.Config.required_fan_ids;
   try {
    var ids=new HashSet<string>(previous??new string[0]);if(enabled)ids.Add(id);else ids.Remove(id);engine.Config.required_fan_ids=ids.ToArray();engine.Config.Save(engine.DataRoot);
    Set("SensorSelectionText",enabled?"Fan selecionado para alertar após uma parada prolongada. A rotação precisa ser observada nesta execução.":"Alerta de parada desativado para este fan.");
   }catch(Exception ex){engine.Config.required_fan_ids=previous;Set("SensorSelectionText","Não foi possível salvar a seleção: "+Util.Clean(ex.Message));}
  }
  void RenderSensors(Snapshot snapshot) {
   SensorFrame frame=snapshot.sensors;bool fresh=SensorData.Fresh(frame,DateTime.UtcNow);
   string status=fresh?"Leitura ativa · "+Local(frame.sampled_utc):frame==null?"Aguardando coletor":frame.status=="disabled"?"Coleta desativada":frame.status=="stale"?"Leitura atrasada · confira o coletor":"Coletor de sensores indisponível";
   Set("SensorStatusText",status);
   var rows=frame==null?new List<SensorReading>():frame.readings??new List<SensorReading>();
   Set("SensorSummaryText",rows.Count(r=>r.kind=="temperature")+" sensores de temperatura · "+rows.Count(r=>r.kind=="fan")+" sensores de rotação"+(frame!=null&&!String.IsNullOrEmpty(frame.error)?" · "+frame.error:""));
   var ids=new HashSet<string>(rows.Select(r=>r.id));
   foreach(var old in temperatureRows.Where(r=>!ids.Contains(r.Id)).ToArray())temperatureRows.Remove(old);
   foreach(var old in fanRows.Where(r=>!ids.Contains(r.Id)).ToArray())fanRows.Remove(old);
   foreach(var reading in rows) {
    string value=fresh&&SensorData.Valid(reading)?reading.value.Value.ToString(reading.kind=="fan"?"0":"0.0")+(reading.kind=="fan"?" RPM":" °C"):"—";
    if(reading.kind=="temperature") {
     var row=temperatureRows.FirstOrDefault(r=>r.Id==reading.id);if(row==null){row=new SensorDisplayRow{Id=reading.id,Name=reading.name,Hardware=reading.hardware};temperatureRows.Add(row);}row.Value=value;
    }else if(reading.kind=="fan") {
     var row=fanRows.FirstOrDefault(r=>r.Id==reading.id);if(row==null){string id=reading.id;row=new FanSensorRow((engine.Config.required_fan_ids??new string[0]).Contains(id),enabled=>WatchFan(id,enabled)){Id=id,Name=reading.name,Hardware=reading.hardware};fanRows.Add(row);}row.Value=value;
    }
   }
   double? cpu=SensorData.Maximum(frame,"cpu");
   Set("CpuDetail",cpu.HasValue?cpu.Value.ToString("0.0")+" °C · máximo dos sensores de CPU":Environment.ProcessorCount+" processadores lógicos");
  }
 }
}
