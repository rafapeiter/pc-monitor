using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Security.Principal;
using System.Text;
using System.Threading;
using LibreHardwareMonitor.Hardware;

namespace PCMonitor {
 public static class SensorHost {
  static long sequence;
  static string Group(HardwareType type) {
   string name=type.ToString().ToLowerInvariant();
   return name.Contains("cpu")?"cpu":name.Contains("gpu")?"gpu":name.Contains("storage")?"storage":name.Contains("motherboard")||name.Contains("superio")?"motherboard":"controller";
  }
  static void Capture(IHardware hardware,List<SensorReading> result) {
   hardware.Update();
   foreach(ISensor sensor in hardware.Sensors) {
    if(sensor.SensorType!=SensorType.Temperature&&sensor.SensorType!=SensorType.Fan)continue;
    if(sensor.SensorType==SensorType.Temperature&&!SensorData.ActualTemperature(sensor.Name))continue;
    double? number=sensor.Value.HasValue?(double?)sensor.Value.Value:null;
    var row=new SensorReading{id=sensor.Identifier.ToString(),name=sensor.Name,hardware=hardware.Name,hardware_id=hardware.Identifier.ToString(),group=Group(hardware.HardwareType),kind=sensor.SensorType==SensorType.Fan?"fan":"temperature",unit=sensor.SensorType==SensorType.Fan?"rpm":"celsius",value=number};
    if(!SensorData.Valid(row))row.value=null;
    result.Add(row);
   }
   foreach(IHardware child in hardware.SubHardware)Capture(child,result);
  }
  static void Write(string root,SensorFrame frame) {
   string destination=Path.Combine(root,"sensors-current.json"),temporary=Path.Combine(root,"sensors-current.tmp");
   File.WriteAllText(temporary,Json.Write(frame),new UTF8Encoding(false));
   if(File.Exists(destination))File.Replace(temporary,destination,null);else File.Move(temporary,destination);
  }
  public static int Main(string[] args) {
   string root=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"PCMonitor");
   int at=Array.IndexOf(args,"--data-dir");if(at>=0&&at+1<args.Length)root=Path.GetFullPath(args[at+1]);Directory.CreateDirectory(root);
   int duration=0;int durationAt=Array.IndexOf(args,"--duration-seconds");if(durationAt>=0&&(durationAt+1>=args.Length||!Int32.TryParse(args[durationAt+1],out duration)||duration<1||duration>300))return 2;
   DateTime deadline=duration>0?DateTime.UtcNow.AddSeconds(duration):DateTime.MaxValue;
   string token;using(var sha=SHA256.Create())token=BitConverter.ToString(sha.ComputeHash(Encoding.UTF8.GetBytes(WindowsIdentity.GetCurrent().User.Value+"|"+root.ToLowerInvariant()))).Replace("-","").Substring(0,24);
   bool created;using(var mutex=new Mutex(true,"Local\\PCMonitorSensors-"+token,out created)) {
    if(!created)return 0;
    Computer computer=null;
    try {
     computer=new Computer{IsCpuEnabled=true,IsGpuEnabled=true,IsMotherboardEnabled=true,IsStorageEnabled=true,IsControllerEnabled=true};
     computer.Open();
     do {
      if(!Settings.Read(root).collect_sensors){Write(root,new SensorFrame{status="disabled",sampled_utc=Util.Utc(),sequence=++sequence});if(args.Contains("--once"))return 0;Thread.Sleep(5000);continue;}
      var frame=new SensorFrame{status="ok",sequence=++sequence};
      try {
       foreach(IHardware hardware in computer.Hardware)Capture(hardware,frame.readings);
       frame.sampled_utc=Util.Utc();
       if(frame.readings.Count==0)frame.status="unavailable_no_sensors";
      }catch(Exception ex){frame.status="unavailable_collection_error";frame.error=Util.Clean(ex.Message);frame.sampled_utc=Util.Utc();}
      Write(root,frame);
      if(args.Contains("--once"))return frame.status=="ok"?0:1;
      Thread.Sleep(5000);
     }while(DateTime.UtcNow<deadline);
     return 0;
    }catch(Exception ex){Write(root,new SensorFrame{status="unavailable_startup_error",sampled_utc=Util.Utc(),error=Util.Clean(ex.ToString())});return 1;}
    finally{if(computer!=null)computer.Close();}
   }
  }
 }
}
