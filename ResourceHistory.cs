using System;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Threading.Tasks;
using System.Collections.Generic;

partial class Picker {
 // Store opt-outs only, so new controls default to visible.
 readonly HashSet<string> hiddenFields=new HashSet<string>();
 bool VisibleField(string key){return !hiddenFields.Contains(key);}
 Visibility FieldVisibility(string key){return VisibleField(key)?Visibility.Visible:Visibility.Collapsed;}
 void SaveResourceFile(string path,object value){
  Directory.CreateDirectory(Path.GetDirectoryName(path));
  string tmp=path+"."+Guid.NewGuid().ToString("N")+".tmp";
  try{
   File.WriteAllText(tmp,json.Serialize(value),utf);
   if(File.Exists(path))File.Replace(tmp,path,null);else File.Move(tmp,path);
  }finally{if(File.Exists(tmp))File.Delete(tmp);}
 }
 void InitDisplay(){
  try{
   string file=SettingFile("display.json");
   if(File.Exists(file))hiddenFields.UnionWith(json.Deserialize<string[]>(File.ReadAllText(file)));
  }catch(Exception ex){Record("设置",ex.Message,true);}
 }
 void BindDisplay(UserControl page,Action<string> savedNotice,Action<string> error){
  foreach(CheckBox box in ((Panel)page.FindName("DisplayFields")).Children){
   var key=(string)box.Tag;
   box.IsChecked=VisibleField(key);
   RoutedEventHandler change=(s,e)=>{
    if((box.IsChecked==true)==VisibleField(key))return;
    bool enabled=box.IsChecked==true;
    if(enabled)hiddenFields.Remove(key);else hiddenFields.Add(key);
    try{SaveResourceFile(SettingFile("display.json"),hiddenFields.OrderBy(x=>x).ToArray());}
    catch(Exception ex){
     if(enabled)hiddenFields.Add(key);else hiddenFields.Remove(key);
     box.IsChecked=!enabled;error(ex.Message);return;
    }
    if(performance!=null)performance.UpdateFields();savedNotice("显示设置已保存。");
   };
   box.Checked+=change;box.Unchecked+=change;
  }
 }
 class Footprint {
  public double Gpu{get;set;}
  public double Ram{get;set;}
  public DateTime At{get;set;}
 }
 string ResourceKey(Options o,string device){
  string extra=o.Heretic?adapter:o.AdapterPath;
  string identity=String.Join("\n",WeightFiles(o.FileName).Select(CacheIdentity))+"\n"+CacheIdentity(extra)+"\n"+CacheIdentity(exe)+"\n"+o.Context+"\n"+device;
  using(var hash=System.Security.Cryptography.SHA256.Create())
   return BitConverter.ToString(hash.ComputeHash(utf.GetBytes(identity)),0,16).Replace("-","");
 }
 string HistoryFile(string key){return Absolute(@"data\resource-history\"+key+".json");}
 Footprint ReadPeak(string key){
  var file=HistoryFile(key);
  if(!File.Exists(file))return null;
  var peak=json.Deserialize<Footprint>(File.ReadAllText(file));
  return peak!=null&&peak.Gpu>0&&peak.Ram>0?peak:null;
 }
 bool tracking;
 async void TrackResources(){
  if(tracking||!chatReady||pid==0||runningOptions==null||busy)return;
  tracking=true;
  int id=pid;var live=runningOptions;
  try{
   var hw=new Performance.Sample();
   bool ok=await Task.Run(()=>{hw.Hardware();return engineMemory.Read(this,hw,id);});
   if(!ok||hw.modelRam<=0||hw.modelVram<=0||id!=pid||!chatReady||busy||!w.IsLoaded)return;
   string key=ResourceKey(live,hw.device);
   var old=ReadPeak(key);
   // Keep a simultaneous pair, never combine peaks from two different runs.
   if(old==null||old.Gpu+old.Ram+0.01<hw.modelRam+hw.modelVram){
    SaveResourceFile(HistoryFile(key),new Footprint{Gpu=hw.modelVram,Ram=hw.modelRam,At=DateTime.UtcNow});
    if(currentPage=="Home")RefreshEstimate();
   }
  }catch(Exception ex){System.Diagnostics.Trace.WriteLine(ex);}
  finally{tracking=false;}
 }
 void ShowHistory(Options o,Performance.Sample hw,bool restart){
  var label=Text("Calibrated");label.ToolTip=null;
  label.Foreground=Ink("#53697D");
  try{
   var peak=hw.vram>0?ReadPeak(ResourceKey(o,hw.device)):null;
   if(peak==null){
    label.Text=hw.vram>0?"历史校准   ·   暂无同配置记录，模型就绪后自动采样":"历史校准   ·   无法识别显卡";
    return;
   }
   bool known=hw.ram>0&&(!restart||(hw.modelRam>=0&&hw.modelVram>=0));
   double gpu=Math.Max(0,hw.vused-(restart?hw.modelVram:0))+peak.Gpu;
   double ram=Math.Max(0,hw.ram-hw.available-(restart?hw.modelRam:0))+peak.Ram;
   bool over=known&&(ram>hw.ram||gpu+hw.reserved>hw.vram);
   label.Foreground=Ink(over?"#A45018":"#087765");
   label.Text=String.Format("历史实测   ·   显存 {0:0.00} GiB    内存 {1:0.00} GiB",peak.Gpu,peak.Ram)+
    (known?String.Format("    →    校准后总占用   显存 {0:0.0} GiB    内存 {1:0.0} GiB",gpu,ram):"    ·    总占用未知")+(over?"    ·    超出容量":"");
   label.ToolTip="采样时间 "+peak.At.ToLocalTime().ToString("yyyy-MM-dd HH:mm:ss")+
    "\n同模型、LoRA、上下文、引擎和显卡下，推理进程显存与工作集合计最高时的同一次采样。"+
    "\n校准值按当前其他占用加上实测值计算，已包括当时的 KV。历史负载不代表上下文已用满。";
  }catch(Exception ex){label.Text="历史校准   ·   暂不可用";label.ToolTip=ex.Message;}
 }
}
