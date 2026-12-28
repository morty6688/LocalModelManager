using System;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Collections.Generic;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;

partial class Picker {
 class Profile {
  public string Name{get;set;}
  public string FileName{get;set;}
  public string AdapterPath{get;set;}
  public bool Heretic{get;set;}
  public int Context{get;set;}
  public string[] Tools{get;set;}
  public Tuning Parameters{get;set;}
  public override string ToString(){return Name;}
 }
 static Profile Builtin(string name,int k,string tools,string kv="q8_0",int threads=8,int batch=256,int layers=-1){
  return new Profile{Name=name,Context=k*1024,Tools=tools.Split(new[]{','},StringSplitOptions.RemoveEmptyEntries),
   Parameters=new Tuning{Threads=Math.Min(Environment.ProcessorCount,threads),Batch=batch,Micro=batch/2,Layers=layers,Flash="on",KV=kv}};
 }
 readonly List<Profile> builtins=new List<Profile>{
  Builtin("日常聊天",8,"web,memory"),
  Builtin("编程",32,"context7,filesystem,git,memory"),
  Builtin("长文档",128,"markitdown,filesystem","q4_0"),
  Builtin("极速推理",4,"","q8_0",8,512),
  Builtin("游戏后台",4,"","q4_0",2,128,0)
 };
 List<Profile> custom=new List<Profile>();
 string ProfilePath{get{return SettingFile("presets.json");}}
 ComboBox Profiles{get{return UI<ComboBox>("Profiles");}}
 ComboBox SceneList{get{return TuneUI<ComboBox>("SceneList");}}
 Profile Preview{get{return SceneList.SelectedItem as Profile;}}
 Profile appliedScene;
 string profileRevision;
 bool syncingScenes,profileError;
 void LoadProfiles(){
  string raw=File.Exists(ProfilePath)?File.ReadAllText(ProfilePath):null;
  var items=raw==null?new List<Profile>():json.Deserialize<List<Profile>>(raw);
  if(items==null||items.Any(p=>p==null||String.IsNullOrWhiteSpace(p.Name)||p.Tools==null||String.IsNullOrWhiteSpace(p.FileName)))throw new IOException("场景文件格式错误。");
  profileRevision=raw;custom=items;profileError=false;
  foreach(var x in items)x.Parameters=x.Parameters??ReadTuning(x.FileName);
  syncingScenes=true;
  try{Profiles.ItemsSource=builtins.Concat(custom).ToList();}
  finally{syncingScenes=false;}
 }
 void SyncScenes(Profile prefer=null){
  if(syncingScenes||loading||weights==null||Profiles.ItemsSource==null)return;
  var o=Current();
  var keys=new HashSet<string>(Selected());
  string tune=json.Serialize(o.Tune);
  Func<Profile,bool> same=p=>p!=null&&o.FileName!=null&&
   (builtins.Contains(p)?o.Context==Math.Min(p.Context,contextLimit>0?contextLimit:32768)&&keys.SetEquals(p.Tools.Where(checks.ContainsKey)):
   custom.Contains(p)&&SamePath.Equals(p.FileName,o.FileName)&&SamePath.Equals(p.AdapterPath,o.AdapterPath)&&p.Heretic==o.Heretic&&p.Context==o.Context&&keys.SetEquals(p.Tools))&&json.Serialize(p.Parameters)==tune;
  appliedScene=same(prefer)?prefer:same(appliedScene)?appliedScene:custom.Concat(builtins).FirstOrDefault(p=>same(p));
  syncingScenes=true;
  try{
   Profiles.SelectedItem=appliedScene;
   Text("ScenePlaceholder").Visibility=appliedScene==null?Visibility.Visible:Visibility.Collapsed;
   Profiles.ToolTip="选择后立即保存配置，不会重启正在运行的服务。";
  }finally{syncingScenes=false;}
 }
 bool ApplyProfile(Profile p){
  if(p==null||busy||syncingScenes)return false;
  try{
   bool local=!builtins.Contains(p);
   var live=Current();
   var scene=local?p:new Profile{FileName=live.FileName,Heretic=live.Heretic,AdapterPath=live.AdapterPath,
    Context=Math.Min(p.Context,contextLimit>0?contextLimit:32768),Tools=p.Tools.Where(checks.ContainsKey).ToArray(),Parameters=p.Parameters};
   var o=new Options{FileName=scene.FileName,Heretic=scene.Heretic,AdapterPath=scene.AdapterPath,Context=scene.Context,Tune=scene.Parameters};
   if(!CanSelect(o.FileName))throw new IOException("请先下载预设需要的模型。");
   ValidateFile(o.FileName);
   if((o.Heretic&&!Compatible(o.FileName))||(o.AdapterPath!=null&&(!File.Exists(o.AdapterPath)||!edition.Items.Cast<ComboBoxItem>().Any(x=>SamePath.Equals(o.AdapterPath,x.Tag as string)))))
    throw new IOException("预设所需的 LoRA 不可用。");
   var problem=ContextError(o.Context,GgufContext.Read(o.FileName));if(problem!=null)throw new IOException(problem);
   var missing=p.Tools.Where(k=>!checks.ContainsKey(k)).ToArray();
   if(local&&missing.Length>0)throw new IOException("缺少 MCP："+String.Join("、",missing)+"。请先安装。");
   o.Tune.Apply(LaunchTemplate());
   string file=TuneFile(o.FileName);
   string prior=File.Exists(file)?File.ReadAllText(file):null;
   var before=active.Keys.ToArray();
   editDelay.Stop();
   StoreTools(scene.Tools);
   try{
    SaveResourceFile(file,o.Tune);
    try{Persist(o);}
    catch{if(prior==null)File.Delete(file);else ReplaceConfig(file,prior,null);throw;}
   }catch{StoreTools(before);throw;}
   saved=o;Reset();SyncScenes(p);

   string note="已应用「"+p.Name+"」 · "+Length(o.Context)+" · "+scene.Tools.Length+" 项 MCP。"+
    (missing.Length>0?"已跳过未安装的 "+String.Join("、",missing)+"。":"")+(running?"重启服务后生效。":"启动服务时生效。");
   Message(note);SceneStatus(note);Record("预设",note);
   return true;
  }catch(Exception ex){
   SyncScenes();string msg="无法应用预设："+ex.Message;
   Message(msg,true);SceneStatus(msg,true);Record("预设",msg,true);
   return false;
  }
 }
 void SetupExtras(){
  Profiles.SelectionChanged+=(s,e)=>{if(!syncingScenes)ApplyProfile(Profiles.SelectedItem as Profile);};
  Btn("ManageScene").Click+=(s,e)=>Navigate("Tune");
  try{LoadProfiles();}catch(Exception ex){profileError=true;Record("预设",ex.Message,true);Profiles.ItemsSource=builtins;}

  Record("服务","管理器已打开。");
  InitDisplay();
  estimateTimer.Tick+=(s,e)=>TrackResources();
  var liveTimer=new DispatcherTimer{Interval=TimeSpan.FromSeconds(3)};
  liveTimer.Tick+=(s,e)=>{if(w.IsVisible&&w.WindowState!=WindowState.Minimized)RefreshEstimate();};
  w.Activated+=(s,e)=>RefreshEstimate();
  w.Closed+=(s,e)=>{liveTimer.Stop();estimateTimer.Stop();};
  liveTimer.Start();
  estimateTimer.Start();RefreshEstimate();
 }

 UserControl logs;
 readonly object logGate=new object();
 string LogPath{get{return Absolute(@"data\logs\manager.log");}}
 string logFailure;
 static string CleanLog(string text){
  string clean=Regex.Replace(text??"",@"[\r\n\t]+"," ").Trim();
  clean=Regex.Replace(clean,@"(?i)\bhttps?://\S+","[链接]");
  clean=Regex.Replace(clean,@"(?i)(authorization|bearer|password|api[_-]?key|token|secret)\s*[:= ]\s*.*","$1 [已隐藏]");
  return clean.Length>900?clean.Substring(0,900)+"…":clean;
 }
 void Record(string area,string text,bool error=false){
  lock(logGate){
   try{
    var path=LogPath;
    Directory.CreateDirectory(Path.GetDirectoryName(path));
    if(File.Exists(path)&&new FileInfo(path).Length>=1048576){
     if(File.Exists(path+".1"))File.Delete(path+".1");
     File.Move(path,path+".1");
    }
    File.AppendAllText(path,DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss")+"\t"+area+"\t"+(error?"错误":"信息")+"\t"+CleanLog(text)+Environment.NewLine,utf);
    logFailure=null;
   }catch(Exception ex){logFailure=ex.Message;}
  }
  if(w.Dispatcher.CheckAccess()&&logs!=null&&logs.IsVisible)RenderLogs();
 }
 T LogControl<T>(string key) where T:FrameworkElement{return (T)logs.FindName(key);}
 UserControl OpenLogs(){
  if(logs==null){
   logs=PageView("Logs");
   var sourceList=LogControl<ComboBox>("LogSource");
   sourceList.ItemsSource=new[]{"全部来源","服务","MCP","模型下载","运行环境","预设","设置"};
   sourceList.SelectedIndex=0;
   sourceList.SelectionChanged+=(s,e)=>RenderLogs();
   LogControl<TextBox>("LogFilter").TextChanged+=(s,e)=>RenderLogs();
   LogControl<CheckBox>("LogErrors").Checked+=(s,e)=>RenderLogs();
   LogControl<CheckBox>("LogErrors").Unchecked+=(s,e)=>RenderLogs();
   LogControl<Button>("RefreshLogs").Click+=(s,e)=>RenderLogs();
   LogControl<Button>("CopyLogs").Click+=(s,e)=>{
    try{Clipboard.SetText(LogControl<TextBox>("LogBody").Text);LogControl<TextBlock>("LogCount").Text="已复制筛选结果。";}
    catch(Exception ex){LogControl<TextBlock>("LogCount").Text=ex.Message;}
   };
  }
  RenderLogs();return logs;
 }
 void RenderLogs(){
  var count=LogControl<TextBlock>("LogCount");
  try{
   var filter=LogControl<TextBox>("LogFilter").Text.Trim();
   var area=LogControl<ComboBox>("LogSource").SelectedItem as string;
   bool errors=LogControl<CheckBox>("LogErrors").IsChecked==true;
   var rows=new List<string>();
   lock(logGate){
    foreach(var path in new[]{LogPath,LogPath+".1"}){
     if(!File.Exists(path))continue;
     foreach(var line in File.ReadAllLines(path,utf).Reverse()){
      var fields=line.Split('\t');
      if(fields.Length!=4||(area!="全部来源"&&area!=fields[1])||(errors&&fields[2]!="错误")||line.IndexOf(filter,StringComparison.OrdinalIgnoreCase)<0)continue;
      rows.Add(fields[0]+"    "+fields[1]+"  ·  "+fields[2]+"\n"+fields[3]);
      if(rows.Count==500)break;
     }
     if(rows.Count==500)break;
    }
   }
   var body=LogControl<TextBox>("LogBody");
   body.Text=rows.Count==0?"没有匹配的记录。":String.Join("\n\n",rows);body.ScrollToHome();
   LogControl<Button>("CopyLogs").IsEnabled=rows.Count>0;
   count.Text=logFailure!=null?"日志写入失败："+logFailure:rows.Count+" 条  ·  data\\logs  ·  单文件约 1 MiB，保留一份历史文件";
  }catch(Exception ex){count.Text="日志读取失败："+ex.Message;}
 }

 readonly DispatcherTimer estimateTimer=new DispatcherTimer{Interval=TimeSpan.FromSeconds(10)};
 bool estimating;
 const double GiBBytes=1073741824.0;
 static IEnumerable<string> WeightFiles(string file){
  var match=shard.Match(file);
  if(!match.Success){yield return file;yield break;}
  int count=int.Parse(match.Groups[2].Value);
  if(count<1||count>4096)throw new IOException("分片数量无效");
  string stem=file.Substring(0,match.Index);
  for(int i=1;i<=count;i++)yield return stem+"-"+i.ToString("D5")+"-of-"+count.ToString("D5")+".gguf";
 }
 static double WeightSize(string file){return WeightFiles(file).Sum(x=>(double)new FileInfo(x).Length)/GiBBytes;}
 static double CacheSizeFor(string file,int tokens){
  var info=new Dictionary<string,int>();
  GgufContext.Read(file,info);
  Func<string,int> field=suffix=>info.Where(x=>x.Key.EndsWith("."+suffix,StringComparison.Ordinal)).Select(x=>x.Value).FirstOrDefault();
  int blocks=field("block_count"),heads=field("attention.head_count"),kv=field("attention.head_count_kv");
  int key=field("attention.key_length"),value=field("attention.value_length"),interval=field("full_attention_interval");
  if(key==0&&heads>0)key=field("embedding_length")/heads;
  if(value==0)value=key;
  if(blocks<=0||kv<=0||key<=0||value<=0)return -1;
  if(interval>1)blocks=Math.Max(1,(blocks-field("nextn_predict_layers"))/interval);
  return (double)tokens*blocks*kv*((double)key+value)*34/32/GiBBytes;
 }
 static string Forecast(double weights,double kv,double layerShare,Performance.Sample hw,bool restart,bool calibrated,out string tip,out int level){
  // Remove only the outgoing engine, leaving other applications and driver reservations intact.
  bool gpuKnown=hw.vram>0&&(!restart||hw.modelVram>=0);
  bool ramKnown=hw.ram>0&&(!restart||hw.modelRam>=0);
  var budget=new ResourceBudget(hw,restart);
  var estimate=budget.Estimate(weights,kv,layerShare);
  double gpuBase=budget.GpuBase,ramBase=budget.RamBase;
  double gpu=estimate.Gpu,ram=estimate.Ram,total=gpu+ram;
  double gpuLimit=hw.vram-hw.reserved;
  double ramLeft=hw.ram-ramBase-ram;
  Func<double,string> amount=n=>n.ToString("0.0")+" GiB";
  Func<double,double,string> usage=(used,cap)=>used.ToString("0.0")+" / "+amount(cap)+" ("+(used/cap).ToString("0%")+")";
  bool full=gpuKnown&&ramKnown;
  double gpuLeft=gpuLimit-gpuBase-gpu;
  level=full&&!calibrated?budget.Level(estimate):-1;
  string risk=!gpuKnown?"显存分配未知":!ramKnown?"内存基线未知":calibrated?"":RiskText(level,gpuLeft);
  if(kv<0&&level==0){level=-1;risk="未计 KV，余量待确认";}
  string split=hw.vram>0?"显存 "+amount(gpu)+"    内存 "+amount(ram):"总需求 "+amount(total);
  string first="理论预估   ·   "+split+(kv<0?"    KV 未知":"    含 KV "+kv.ToString("0.00")+" GiB");
  string second=(restart?"重载后总占用":"加载后总占用")+"   ·   显存 "+(gpuKnown?usage(gpuBase+gpu,hw.vram):"未知")+
   "    内存 "+(full?usage(ramBase+ram,hw.ram):"未知")+(risk.Length>0?"    ·    "+risk:"");
  tip="全量加载估算，权重及 LoRA "+weights.ToString("0.00")+" GiB，额外开销约 1 GiB。"+(layerShare>=0?"按手动卸载层数比例粗估。":"自动分配时预留 2 GiB 显存。")+"\n"+
   (kv<0?"缺少可靠元数据，未计入 KV。":"所选精度的 KV 已计入一次。实际按层分布在显存或内存，未单独估算两端的 KV。")+"\n"+
   (restart?"先扣除当前推理进程的工作集和独立显存，再估算新模型。":"按当前系统占用加上模型需求估算。")+"\n"+
   (gpuKnown?"预计可用显存 "+amount(Math.Max(0,gpuLimit-gpuBase-gpu))+"（扣除驱动预留 "+amount(hw.reserved)+"）。":"显存基线不可用，模型分配仅供参考。")+
   (full?"预计可用内存 "+amount(Math.Max(0,ramLeft))+"。":"无法可靠计算的总占用显示为未知。")+
   "\n按需加载、内存映射、混合注意力和 MCP 会影响实际占用。"+(calibrated?"\n风险提示以同配置服务实测或跑分校准为准。":RiskHelp);
  return first+"\n"+second;
 }
 async void RefreshEstimate(){
  if(estimating||loading||weights==null||currentPage!="Home"||!w.IsLoaded)return;
  var view=Text("Estimate");var o=Current();
  if(o.FileName==null||ContextError(o.Context,contextLimit)!=null){
   Text("Calibrated").Text="";
   view.Foreground=Ink(RiskColor(-1));view.Text="资源预估   ·   请选择有效的模型和上下文";view.ToolTip=null;return;
  }
  estimating=true;bool retry=false;
  try{
   string extra=o.Heretic?adapter:o.AdapterPath;
   int service=pid;
   var hw=new Performance.Sample();
   var info=await Task.Run(()=>{
    double size=WeightSize(o.FileName)+(extra==null?0:WeightSize(extra));
    hw.Hardware();
    if(service!=0)engineMemory.Read(this,hw,service);
    return new[]{size,TunedCache(o),LayerShare(o)};
   });
   if(!SameOptions(o,Current())||pid!=service){retry=true;return;}
   string tip;int level;
   bool calibrated=ShowHistory(o,hw,service!=0);
   view.Text=Forecast(info[0],info[1],info[2],hw,service!=0,calibrated,out tip,out level);
   view.Foreground=Ink(RiskColor(level));
   view.ToolTip=tip;
  }catch(Exception ex){Text("Calibrated").Text="";view.Foreground=Ink(RiskColor(-1));view.Text="资源预估   ·   暂不可用";view.ToolTip=ex.Message;}
  finally{estimating=false;if(retry)RefreshEstimate();}
 }
}
