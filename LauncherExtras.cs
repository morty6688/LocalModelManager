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
  public override string ToString(){return Name;}
 }
 string ProfilePath{get{return SettingFile("presets.json");}}
 ComboBox Profiles{get{return UI<ComboBox>("Profiles");}}
 Profile SelectedProfile{get{return Profiles.SelectedItem as Profile;}}
 List<Profile> builtins=new List<Profile>{
  new Profile{Name="日常聊天",Context=8192,Tools=new[]{"web","memory"}},
  new Profile{Name="编程",Context=32768,Tools=new[]{"context7","filesystem","git","memory"}},
  new Profile{Name="长文档",Context=65536,Tools=new[]{"markitdown","filesystem"}}
 };
 List<Profile> custom=new List<Profile>();
 string profileRevision;
 bool deleting;
 void LoadProfiles(string pick=null){
  string raw=File.Exists(ProfilePath)?File.ReadAllText(ProfilePath):null;
  var items=raw==null?new List<Profile>():json.Deserialize<List<Profile>>(raw);
  if(items==null||items.Any(p=>p==null||String.IsNullOrWhiteSpace(p.Name)||p.Tools==null||String.IsNullOrWhiteSpace(p.FileName)))
   throw new IOException("预设文件格式错误。");
  profileRevision=raw;custom=items;
  Profiles.ItemsSource=builtins.Concat(custom).ToList();
  Profiles.SelectedItem=Profiles.Items.Cast<Profile>().FirstOrDefault(p=>p.Name==pick)??builtins[0];
 }
 void ProfileDetails(){
  var p=SelectedProfile;if(p==null)return;
  bool local=custom.Contains(p);
  Btn("DeleteProfile").IsEnabled=local;
  var names=p.Tools.Select(k=>checks.ContainsKey(k)?System.Windows.Automation.AutomationProperties.GetName(checks[k]):k+"（未安装）");
  string label=Length(p.Context)+"  ·  "+p.Tools.Length+" 项 MCP";
  Text("ProfileHint").Text="预设内容  ·  "+label;
  Profiles.ToolTip=Text("ProfileHint").ToolTip=(local?Short(p.FileName)+"  /  "+(p.Heretic?"去锁版":p.AdapterPath==null?"原版":Short(p.AdapterPath)):"沿用当前模型和版本")+"\n"+label+"\n"+String.Join("、",names);
 }
 void EditProfile(bool remove){
  var p=SelectedProfile;deleting=remove;
  UI<DockPanel>("ProfileEdit").Visibility=Visibility.Visible;
  UI<DockPanel>("PresetBar").Visibility=Visibility.Collapsed;
  var name=UI<TextBox>("ProfileName");
  name.Text=custom.Contains(p)?p.Name:"";name.IsReadOnly=remove;
  Text("EditHint").Text=remove?"删除预设？不会删除模型或工具。":"保存当前模型、版本、上下文和 MCP";
  if(remove)Btn("ConfirmProfile").Content="确认删除";
  else{UpdateProfileAction();name.Focus();name.SelectAll();}
 }
 void UpdateProfileAction(){
  if(!deleting)Btn("ConfirmProfile").Content=custom.Any(x=>String.Equals(x.Name,UI<TextBox>("ProfileName").Text.Trim(),StringComparison.OrdinalIgnoreCase))?"覆盖预设":"保存预设";
 }
 void EndEdit(){
  UI<DockPanel>("ProfileEdit").Visibility=Visibility.Collapsed;
  UI<DockPanel>("PresetBar").Visibility=Visibility.Visible;
 }
 void ConfirmProfile(){
  try{
   string name=UI<TextBox>("ProfileName").Text.Trim();
   if(name.Length==0||builtins.Any(x=>x.Name==name))throw new Exception("请输入预设名称，不能与内置预设同名。");
   var items=custom.Where(x=>!String.Equals(x.Name,name,StringComparison.OrdinalIgnoreCase)).ToList();
   if(!deleting){
    if(!SaveOptions())return;
    var o=Current();
    items.Add(new Profile{Name=name,FileName=o.FileName,Context=o.Context,Heretic=o.Heretic,AdapterPath=o.AdapterPath,Tools=Selected()});
   }
   if((File.Exists(ProfilePath)?File.ReadAllText(ProfilePath):null)!=profileRevision)throw new Exception("预设文件已变化，请重新打开管理器。");
   string next=json.Serialize(items);
   if(profileRevision==null){
    string temp=ProfilePath+"."+Guid.NewGuid().ToString("N")+".tmp";
    try{File.WriteAllText(temp,next,utf);File.Move(temp,ProfilePath);}
    finally{if(File.Exists(temp))File.Delete(temp);}
   }else ReplaceConfig(ProfilePath,next,null);
   LoadProfiles(name);EndEdit();
   ProfileNotice(deleting?"已删除预设。":"已保存自定义预设。",false);
  }catch(Exception ex){ProfileNotice(ex.Message,true);}
 }
 void ProfileNotice(string note,bool error){
  Message(note,error);Record("预设",note,error);
 }
 void ApplyProfile(){
  var p=SelectedProfile;
  if(p==null||busy)return;
  try{
   bool local=custom.Contains(p);
   var o=local?new Options{FileName=p.FileName,Heretic=p.Heretic,AdapterPath=p.AdapterPath}:Current();
   if(!CanSelect(o.FileName))throw new IOException("请先下载或选择预设需要的模型。");
   if((o.Heretic&&!Compatible(o.FileName))||(o.AdapterPath!=null&&!edition.Items.Cast<ComboBoxItem>().Any(x=>SamePath.Equals(o.AdapterPath,x.Tag as string))))
    throw new IOException("预设所需的 LoRA 不可用。");
   int max=GgufContext.Read(o.FileName);
   o.Context=!local&&max>0?Math.Min(max,p.Context):p.Context;
   var problem=ContextError(o.Context,max);if(problem!=null)throw new IOException(problem);
   var missing=p.Tools.Where(k=>!checks.ContainsKey(k)).ToArray();
   if(local&&missing.Length>0)throw new IOException("预设缺少 MCP："+String.Join("、",missing)+"。请先安装。");
   var keys=p.Tools.Where(checks.ContainsKey).Distinct().ToArray();
   if(keys.Length==0&&p.Tools.Length>0)throw new IOException("请先安装预设需要的 MCP："+String.Join("、",missing));
   editDelay.Stop();
   var before=active.Keys.ToArray();
   StoreTools(keys);
   try{Persist(o);}
   catch{StoreTools(before);throw;}
   saved=o;Reset();
   ProfileNotice("已应用「"+p.Name+"」 · "+Length(o.Context)+" · "+keys.Length+" 项 MCP。"+
    (missing.Length>0?"已跳过未安装的 "+String.Join("、",missing)+"。":"")+
    (running?"重启服务后生效。":"启动服务时生效。"),false);
  }catch(Exception ex){ProfileNotice("无法应用预设："+ex.Message,true);}
 }
 void SetupExtras(){
  Profiles.SelectionChanged+=(s,e)=>ProfileDetails();
  Btn("UseProfile").Click+=(s,e)=>ApplyProfile();
  Btn("SaveProfile").Click+=(s,e)=>EditProfile(false);
  Btn("DeleteProfile").Click+=(s,e)=>EditProfile(true);
  Btn("CancelProfile").Click+=(s,e)=>EndEdit();
  Btn("ConfirmProfile").Click+=(s,e)=>ConfirmProfile();
  UI<TextBox>("ProfileName").TextChanged+=(s,e)=>UpdateProfileAction();
  try{LoadProfiles();}catch(Exception ex){Record("预设",ex.Message,true);Btn("SaveProfile").IsEnabled=false;Profiles.ItemsSource=builtins;Profiles.SelectedIndex=0;}
  Record("服务","管理器已打开。");
  InitDisplay();
  estimateTimer.Tick+=(s,e)=>{TrackResources();RefreshEstimate();};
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
 static string Forecast(double weights,double kv,Performance.Sample hw,bool restart,out string tip,out bool warn){
  // Remove only the outgoing engine, leaving other applications and driver reservations intact.
  bool gpuKnown=hw.vram>0&&(!restart||hw.modelVram>=0);
  bool ramKnown=hw.ram>0&&(!restart||hw.modelRam>=0);
  double gpuBase=Math.Max(0,hw.vused-(restart?hw.modelVram:0));
  double ramBase=Math.Max(0,hw.ram-hw.available-(restart?hw.modelRam:0));
  double total=weights+Math.Max(0,kv)+1;
  double gpu=Math.Min(total,Math.Max(0,hw.vram-hw.reserved-(gpuKnown?gpuBase:0)-2));
  double ram=total-gpu;
  double gpuLimit=hw.vram-hw.reserved;
  double ramLeft=hw.ram-ramBase-ram;
  Func<double,string> amount=n=>n.ToString("0.0")+" GiB";
  Func<double,double,string> usage=(used,cap)=>used.ToString("0.0")+" / "+amount(cap)+" ("+(used/cap).ToString("0%")+")";
  bool full=gpuKnown&&ramKnown;
  warn=full&&ramLeft<1||gpuKnown&&gpu<1;
  string risk=!gpuKnown?"显存分配未知":!ramKnown?"内存基线未知":ramLeft<0?"内存超出 "+amount(-ramLeft):ramLeft<1?"内存紧张":gpu<1?"显存紧张":kv<0?"未计 KV":"预计可容纳";
  string split=hw.vram>0?"显存 "+amount(gpu)+"    内存 "+amount(ram):"总需求 "+amount(total);
  string first="理论预估   ·   "+split+(kv<0?"    KV 未知":"    含 KV "+kv.ToString("0.00")+" GiB");
  string second=(restart?"重载后总占用":"加载后总占用")+"   ·   显存 "+(gpuKnown?usage(gpuBase+gpu,hw.vram):"未知")+
   "    内存 "+(full?usage(ramBase+ram,hw.ram):"未知")+"    ·    "+risk;
  tip="全量加载估算，权重及 LoRA "+weights.ToString("0.00")+" GiB，额外开销约 1 GiB，预留 2 GiB 显存。\n"+
   (kv<0?"缺少可靠元数据，未计入 KV。":"Q8_0 KV 已计入一次。实际按层分布在显存或内存，未单独估算两端的 KV。")+"\n"+
   (restart?"先扣除当前推理进程的工作集和独立显存，再估算新模型。":"按当前系统占用加上模型需求估算。")+"\n"+
   (gpuKnown?"预计可用显存 "+amount(Math.Max(0,gpuLimit-gpuBase-gpu))+"（扣除驱动预留 "+amount(hw.reserved)+"）。":"显存基线不可用，模型分配仅供参考。")+
   (full?"预计可用内存 "+amount(Math.Max(0,ramLeft))+"。":"无法可靠计算的总占用显示为未知。")+
   "\n按需加载、内存映射、混合注意力和 MCP 会影响实际占用。";
  return first+"\n"+second;
 }
 async void RefreshEstimate(){
  if(estimating||loading||weights==null||currentPage!="Home"||!w.IsLoaded)return;
  var view=Text("Estimate");var o=Current();
  if(o.FileName==null||ContextError(o.Context,contextLimit)!=null){
   Text("Calibrated").Text="";
   view.Text="资源预估   ·   请选择有效的模型和上下文";view.ToolTip=null;return;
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
    return new[]{size,CacheSizeFor(o.FileName,o.Context)};
   });
   if(!SameOptions(o,Current())||pid!=service){retry=true;return;}
   string tip;bool warn;
   ShowHistory(o,hw,service!=0);
   view.Text=Forecast(info[0],info[1],hw,service!=0,out tip,out warn);
   view.Foreground=Ink(warn?"#A45018":"#36586A");
   view.ToolTip=tip;
  }catch(Exception ex){Text("Calibrated").Text="";view.Text="资源预估   ·   暂不可用";view.ToolTip=ex.Message;}
  finally{estimating=false;if(retry)RefreshEstimate();}
 }
}

