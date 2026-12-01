using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;

namespace PCMonitor {
 public class SensorReading {
  public string id,name,hardware,hardware_id,group,kind,unit;
  public double? value;
 }
 public class SensorFrame {
  public int schema_version=1;
  public string source="LibreHardwareMonitor",status="warming_up",sampled_utc,error;
  public long sequence;
  public List<SensorReading> readings=new List<SensorReading>();
 }
 public static class SensorData {
  public const int FreshSeconds=20;
  public static bool ActualTemperature(string name){return !String.IsNullOrEmpty(name)&&name.IndexOf("Distance",StringComparison.OrdinalIgnoreCase)<0&&name.IndexOf("Warning Temperature",StringComparison.OrdinalIgnoreCase)<0&&name.IndexOf("Critical Temperature",StringComparison.OrdinalIgnoreCase)<0;}
  public static bool Fresh(SensorFrame frame,DateTime now) {
   DateTime stamp;
   if(frame==null||frame.status!="ok"||!DateTime.TryParse(frame.sampled_utc,Util.Inv,DateTimeStyles.RoundtripKind,out stamp))return false;
   double age=(now-stamp.ToUniversalTime()).TotalSeconds;
   return age>=-5&&age<=FreshSeconds;
  }
  public static bool Valid(SensorReading r) {
   if(r==null||String.IsNullOrEmpty(r.id)||r.id.Length>256||!r.value.HasValue)return false;
   double n=r.value.Value;if(Double.IsNaN(n)||Double.IsInfinity(n))return false;
   return r.kind=="temperature"&&r.unit=="celsius"&&ActualTemperature(r.name)&&n>=-20&&n<=150 || r.kind=="fan"&&r.unit=="rpm"&&n>=0&&n<=40000;
  }
  public static SensorFrame Read(string root,DateTime now) {
   string path=Path.Combine(root,"sensors-current.json");
   try {
    if(!File.Exists(path))return new SensorFrame{status="unavailable_collector_not_running"};
    if(new FileInfo(path).Length>512*1024)throw new InvalidDataException("Leitura dos sensores excedeu o limite.");
    SensorFrame frame=Json.Serializer().Deserialize<SensorFrame>(File.ReadAllText(path));
    if(frame==null||frame.source!="LibreHardwareMonitor"||frame.readings==null||frame.readings.Count>512)throw new InvalidDataException("Formato dos sensores inválido.");
    frame.error=Util.Clean(frame.error);
    frame.readings=frame.readings.Where(r=>r!=null&&!String.IsNullOrEmpty(r.id)).GroupBy(r=>r.id).Select(g=>g.First()).ToList();
    foreach(var r in frame.readings){r.name=Util.Clean(r.name);r.hardware=Util.Clean(r.hardware);if(!Valid(r))r.value=null;}
    if(frame.status=="ok"&&!Fresh(frame,now))frame.status="stale";
    return frame;
   }catch(Exception ex){return new SensorFrame{status="unavailable_read_error",error=Util.Clean(ex.Message)};}
  }
  public static double? Maximum(SensorFrame frame,string group) {
   if(!Fresh(frame,DateTime.UtcNow))return null;
   var numbers=frame.readings.Where(r=>r.group==group&&r.kind=="temperature"&&Valid(r)).Select(r=>r.value.Value).ToArray();
   return numbers.Length==0?null:(double?)numbers.Max();
  }
 }
 public class SensorWarning {public string category,message;public object details;}
 public sealed class SensorAlerts {
  readonly Dictionary<string,DateTime> since=new Dictionary<string,DateTime>(),last=new Dictionary<string,DateTime>();
  readonly HashSet<string> spinning=new HashSet<string>();
  DateTime lastTick=DateTime.MinValue;string previousSourceStamp;
  public void Reset(){since.Clear();spinning.Clear();lastTick=DateTime.MinValue;previousSourceStamp=null;}
  public List<SensorWarning> Evaluate(SensorFrame frame,Settings config,DateTime now) {
   var output=new List<SensorWarning>();
   if(!config.collect_sensors||!config.sensor_alerts||!SensorData.Fresh(frame,now)){Reset();return output;}
   // Repeated copies of one hardware sample never count as new evidence.
   if(frame.sampled_utc==previousSourceStamp)return output;
   if(lastTick!=DateTime.MinValue&&(now-lastTick).TotalSeconds>SensorData.FreshSeconds)Reset();
   previousSourceStamp=frame.sampled_utc;lastTick=now;
   var active=new HashSet<string>();
   var valid=frame.readings.Where(SensorData.Valid).ToList();
   var temperatures=valid.Where(r=>r.kind=="temperature"&&!(r.group=="gpu"&&(r.name??"").IndexOf("Hot Spot",StringComparison.OrdinalIgnoreCase)>=0)).GroupBy(r=>r.hardware_id??r.id).Select(g=>g.OrderByDescending(r=>r.value).First());
   foreach(var r in temperatures.Concat(valid.Where(r=>r.kind=="fan"))) {
    if(r.kind=="temperature") {
     bool hotspot=(r.name??"").IndexOf("Hot Spot",StringComparison.OrdinalIgnoreCase)>=0;
     double limit=r.group=="cpu"?config.cpu_temperature_limit_c:r.group=="gpu"&&!hotspot?config.gpu_temperature_limit_c:r.group=="storage"?config.storage_temperature_limit_c:Double.PositiveInfinity;
     if(r.value>=limit)Consider("temperature:"+(r.hardware_id??r.id),"temperature_high",r,config.sensor_alert_seconds,now,active,output,"Temperatura elevada: "+r.hardware+" / "+r.name,new{sensor_id=r.id,hardware=r.hardware,value_c=r.value,limit_c=limit,duration_seconds=config.sensor_alert_seconds,threshold_is_heuristic=true});
    }else if(r.kind=="fan") {
     if(r.value>0)spinning.Add(r.id);
     bool watched=config.required_fan_ids!=null&&config.required_fan_ids.Contains(r.id);
     bool hot=valid.Any(t=>t.kind=="temperature"&&(r.group=="gpu"?t.group=="gpu"&&t.hardware_id==r.hardware_id&&(t.name??"").IndexOf("Hot Spot",StringComparison.OrdinalIgnoreCase)<0&&t.value>=75:r.group=="motherboard"&&t.group=="cpu"&&t.value>=80));
     // Automatic checks require prior rotation and heat; cold zero-RPM mode is normal.
     if((watched||hot)&&spinning.Contains(r.id)&&r.value==0)Consider("fan:"+r.id,watched?"fan_stopped":"fan_stopped_hot",r,config.sensor_alert_seconds,now,active,output,"Fan parou após registrar rotação"+(watched?": ":" com temperatura elevada: ")+r.hardware+" / "+r.name,new{sensor_id=r.id,hardware=r.hardware,rpm=0,duration_seconds=config.sensor_alert_seconds,threshold_is_heuristic=true,requires_user_review=true});
    }
   }
   var present=new HashSet<string>(valid.Where(r=>r.kind=="fan").Select(r=>r.id));
   foreach(string id in (config.required_fan_ids??new string[0]).Where(id=>spinning.Contains(id)&&!present.Contains(id)))Consider("fan_missing:"+id,"fan_sensor_missing",null,config.sensor_alert_seconds,now,active,output,"Sensor de um fan monitorado deixou de responder",new{sensor_id=id,duration_seconds=config.sensor_alert_seconds,note="Ausência de leitura não comprova parada do fan."});
   foreach(string key in since.Keys.Where(k=>!active.Contains(k)).ToArray())since.Remove(key);
   return output;
  }
  void Consider(string key,string category,SensorReading reading,int duration,DateTime now,HashSet<string> active,List<SensorWarning> output,string message,object details) {
   active.Add(key);if(!since.ContainsKey(key))since[key]=now;
   DateTime previous;
   if((now-since[key]).TotalSeconds>=duration&&(!last.TryGetValue(key,out previous)||(now-previous).TotalMinutes>=5)) {
    last[key]=now;output.Add(new SensorWarning{category=category,message=message,details=details});
   }
  }
 }
}
