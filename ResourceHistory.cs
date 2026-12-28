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
 class ResourceBudget {
  public double GpuBase,RamBase,GpuFree,RamFree;
  public ResourceBudget(Performance.Sample hw,bool restart){
   GpuBase=Math.Max(0,hw.vused-(restart?hw.modelVram:0));
   RamBase=Math.Max(0,hw.ram-hw.available-(restart?hw.modelRam:0));
   GpuFree=hw.vram-hw.reserved-GpuBase;
   RamFree=hw.ram-RamBase;
  }
  public Footprint Estimate(double weights,double kv,double share){
   return Split(weights+Math.Max(0,kv)+1,share);
  }
  public Footprint Split(double total,double share){
   double gpu=share>=0?total*share:Math.Min(total,Math.Max(0,GpuFree-2));
   return new Footprint{Gpu=gpu,Ram=total-gpu};
  }
  public int Level(Footprint p){return ResourceLevel(GpuFree-p.Gpu,RamFree-p.Ram);}
  public string Summary(Footprint p,bool unknown=false){
   double g=GpuFree-p.Gpu,r=RamFree-p.Ram+Math.Min(0,g);
   string risk=unknown&&Level(p)==0?"未计 KV，余量待确认":RiskText(Level(p),g);
   return String.Format("{0} · {1} · 显存{2} {3:0.00} GiB · 内存{4} {5:0.00} GiB",Source(p),risk,
    g<0?"缺口":"余量",Math.Abs(g),r<0?"缺口":"余量",Math.Abs(r));
  }
 }
 static string Source(Footprint p){return p.At!=default(DateTime)?"服务实测":p.Benchmark?"跑分校准":"理论预估";}
 static Footprint BenchmarkPeak(IEnumerable<BenchResult> rows,string key){
  var x=rows.Where(b=>!b.Legacy&&b.Key==key&&b.Ram>0&&b.Gpu>=0&&(b.Gpu>0||b.Tune!=null&&b.Tune.Layers==0))
   .OrderByDescending(b=>b.Gpu+b.Ram).FirstOrDefault();
  return x==null?null:new Footprint{Gpu=x.Gpu,Ram=x.Ram,Benchmark=true};
 }
 Footprint Calibration(string key,IEnumerable<BenchResult> rows){
  try{var peak=ReadPeak(key);if(peak!=null)return peak;}
  catch(Exception ex){System.Diagnostics.Trace.WriteLine(ex);}
  return BenchmarkPeak(rows,key);
 }
 List<BenchResult> CalibrationRows(Options o){
  try{return ReadResults(o);}catch(Exception ex){System.Diagnostics.Trace.WriteLine(ex);return new List<BenchResult>();}
 }

 class Footprint {
  internal bool Benchmark;
  public double Gpu{get;set;}
  public double Ram{get;set;}
  public DateTime At{get;set;}
 }
 string ResourceKey(Options o,string device){
  string extra=o.Heretic?adapter:o.AdapterPath;
  string identity=String.Join("\n",WeightFiles(o.FileName).Select(CacheIdentity))+"\n"+CacheIdentity(extra)+"\n"+CacheIdentity(exe)+"\n"+o.Context+"\n"+device+TuneSuffix(o);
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
 // GiB. A VRAM shortfall may shift work to RAM; it need not prevent startup.
 static int ResourceLevel(double gpuLeft,double ramLeft){
  double remaining=ramLeft+Math.Min(0,gpuLeft);
  if(remaining < -1)return 2;
  return gpuLeft<1||remaining<2?1:0;
 }
 static string RiskText(int level,double gpuLeft){
  if(level==2)return "资源严重不足，存在启动失败风险";
  if(level==1)return (gpuLeft<1?"显存":"内存")+"紧张，可能降低推理速度";
  return "资源充足";
 }
 static string RiskColor(int level){
  return level==2?"#B42318":level==1?"#A45018":level==0?"#087765":"#36586A";
 }
 const string RiskHelp="\n每 3 秒更新。显存缺口按转入内存估算，调整后内存缺口超过 1 GiB 为红色；否则显存余量低于 1 GiB 或调整后内存余量低于 2 GiB 为橙色。仅供参考，不限制启动。";
 bool ShowHistory(Options o,Performance.Sample hw,bool restart){
  var label=Text("Calibrated");label.ToolTip=null;
  label.Foreground=Ink("#53697D");
  try{
   var peak=hw.vram>0?Calibration(ResourceKey(o,hw.device),CalibrationRows(o)):null;
   if(peak==null){
    label.Text=hw.vram>0?"历史校准   ·   暂无同配置记录，模型就绪后自动采样":"历史校准   ·   无法识别显卡";
    return false;
   }
   bool known=hw.ram>0&&(!restart||(hw.modelRam>=0&&hw.modelVram>=0));
   var budget=new ResourceBudget(hw,restart);
   double gpu=budget.GpuBase+peak.Gpu,ram=budget.RamBase+peak.Ram;
   double gpuLeft=budget.GpuFree-peak.Gpu;
   int level=known?budget.Level(peak):-1;
   label.Foreground=Ink(RiskColor(level));
   label.Text=String.Format(Source(peak)+"   ·   显存 {0:0.00} GiB    内存 {1:0.00} GiB",peak.Gpu,peak.Ram)+
    (known?String.Format("    →    校准后总占用   显存 {0:0.0} GiB    内存 {1:0.0} GiB",gpu,ram):"    ·    总占用未知")+(known?"    ·    "+RiskText(level,gpuLeft):"");
   label.ToolTip=(peak.Benchmark?"同配置短提示跑分中显存和内存峰值合计最高的一条。两项峰值可能出现于不同时刻。":"采样时间 "+peak.At.ToLocalTime().ToString("yyyy-MM-dd HH:mm:ss")+
    "\n同模型、LoRA、上下文、引擎和显卡下，推理进程显存与工作集合计最高时的同一次采样。")+
    "\n校准值按当前其他占用加上实测值计算，已包括当时的 KV。历史负载不代表上下文已用满。"+RiskHelp;
   return known;
  }catch(Exception ex){label.Text="历史校准   ·   暂不可用";label.ToolTip=ex.Message;return false;}
 }
}
