using System;
using System.IO;
namespace PCMonitor {
 public static class UpdateHost {
  public static int Main(string[] args){if(args.Length!=2||args[0]!="--plan")return 2;try{return UpdateApply.Run(Path.GetFullPath(args[1]));}catch{return 1;}}
 }
}
