using System;
using System.Diagnostics;
using System.IO;
using System.Management;
using System.Runtime.InteropServices;
using System.Collections.Generic;
using System.Linq;
using System.Windows.Controls;

partial class Picker {
 class CacheSettings {
  public bool Enabled {get;set;}
  public int TotalGiB{get;set;}
  public int LimitGiB {get;set;}
  public CacheSettings(){Enabled=true;LimitGiB=4;}
 }
 string CacheSettingsPath {get{return SettingFile("disk-cache.json");}}
 string CacheRoot {get{return Path.Combine(ModelsRoot,"data","prompt-cache");}}
 CacheSettings ReadCache(){
  if(!File.Exists(CacheSettingsPath))return new CacheSettings();
  var value=json.Deserialize<CacheSettings>(File.ReadAllText(CacheSettingsPath));
  if(value==null||value.TotalGiB<0||value.TotalGiB>4096||value.LimitGiB<1||value.LimitGiB>64)throw new IOException("磁盘缓存设置无效，请在设置页重新保存。");
  return value;
 }
 void WriteCache(CacheSettings value){
  var path=CacheSettingsPath;
  var temp=path+"."+Guid.NewGuid().ToString("N");
  try{
   File.WriteAllText(temp,json.Serialize(value),utf);
   if(File.Exists(path))File.Replace(temp,path,null);else File.Move(temp,path);
  }finally{if(File.Exists(temp))File.Delete(temp);}
 }
 static string CacheIdentity(string file){
  if(file==null)return "-";
  var info=new FileInfo(file);
  return info.Name+"|"+info.Length+"|"+info.LastWriteTimeUtc.Ticks;
 }
 string CacheArgs(Options model,string extra){
  var settings=ReadCache();
  if(!settings.Enabled)return "";
  // Separate incompatible model, adapter and engine states even when their token prefixes match.
  string identity=CacheIdentity(model.FileName)+"\n"+CacheIdentity(extra)+"\n"+CacheIdentity(exe)+"\n"+model.Context+TuneSuffix(model);
  string key=GroupKey(identity);
  var info=Describe(model.FileName,extra,model.Context);info.Used=DateTime.UtcNow;RememberCache(key,info);
  var dir=Directory.CreateDirectory(Path.Combine(CacheRoot,key));
  return " --cache-disk \""+dir.FullName+"\" --cache-disk-max-size "+((settings.TotalGiB==0?settings.LimitGiB:Math.Min(settings.TotalGiB,settings.LimitGiB))*1024)+" --cache-disk-min-tokens 1024";
 }

 // CREATE_NO_WINDOW gives llama-server a separate, hidden console. Signal that console
 // only when it contains the server and its own children, never another application.
 [DllImport("kernel32.dll")] static extern bool AttachConsole(uint processId);
 [DllImport("kernel32.dll")] static extern bool SetConsoleCtrlHandler(IntPtr fn,bool ignore);
 [DllImport("kernel32.dll")] static extern bool GenerateConsoleCtrlEvent(uint code,uint group);
 [DllImport("kernel32.dll")] static extern uint GetConsoleProcessList([Out] uint[] ids,uint count);
 static bool PrivateConsole(uint server){
  var ids=new uint[128];
  uint n=GetConsoleProcessList(ids,(uint)ids.Length);
  if(n==0||n>ids.Length||!ids.Take((int)n).Contains(server))return false;
  var allowed=new HashSet<uint>{server,(uint)Process.GetCurrentProcess().Id};
  var others=ids.Take((int)n).Where(id=>!allowed.Contains(id)).ToArray();
  if(others.Length==0)return true;
  var parents=new Dictionary<uint,uint>();
  using(var query=new ManagementObjectSearcher("SELECT ProcessId,ParentProcessId FROM Win32_Process"))
  using(var rows=query.Get())
   foreach(ManagementObject row in rows)parents[(uint)row["ProcessId"]]=(uint)row["ParentProcessId"];
  foreach(uint child in others){
   uint id=child;int depth=0;
   while(id!=server){
    if(++depth>32||!parents.TryGetValue(id,out id))return false;
   }
  }
  return true;
 }
 // The manager must never attach to the server console. A CTRL_C_EVENT
 // can arrive after FreeConsole resets the caller's ignore flag, killing the UI.
 static int SignalServer(string[] args){
  try{
   int id;long ticks;
   if(args.Length!=4||!int.TryParse(args[1],out id)||!long.TryParse(args[2],out ticks))return 2;
   using(var server=Process.GetProcessById(id)){
    if(server.SessionId!=Process.GetCurrentProcess().SessionId||server.StartTime.ToUniversalTime().Ticks!=ticks||
       !server.ProcessName.Equals("llama-server",StringComparison.OrdinalIgnoreCase)||
       !SamePath.Equals(server.MainModule.FileName,args[3]))return 3;
    if(!AttachConsole((uint)id))return 4;
    // Keep the ignore flag set until this short-lived process exits.
    if(!SetConsoleCtrlHandler(IntPtr.Zero,true)||!PrivateConsole((uint)id)||server.HasExited)return 5;
    return GenerateConsoleCtrlEvent(0,0)?0:6;
   }
  }catch(Exception){return 7;}
 }
 static bool RequestShutdown(Process server){
  try{
   var args="--signal-server "+server.Id+" "+server.StartTime.ToUniversalTime().Ticks+" \""+server.MainModule.FileName+"\"";
   var info=new ProcessStartInfo(typeof(Picker).Assembly.Location,args){UseShellExecute=false,CreateNoWindow=true};
   using(var helper=Process.Start(info)){
    if(!helper.WaitForExit(8000)){helper.Kill();return false;}
    return helper.ExitCode==0||helper.ExitCode==unchecked((int)0xc000013a);
   }
  }catch(Exception){return false;}
 }
}
