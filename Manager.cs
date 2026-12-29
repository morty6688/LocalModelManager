using System;
using System.IO;
using System.Linq;
using System.Net;
using System.Text.RegularExpressions;
using System.Collections.Generic;
using System.Diagnostics;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Threading;
using Map=System.Collections.Generic.Dictionary<string,object>;

partial class Picker {
 const string qwen="Qwen4-35B-A3B-UD-IQ3_XXS-00001-of-00002.gguf";
 const string lora="Qwen4-35B-A3B-Uncensored-Heretic-v3-LoRA.gguf";
 class Options {
  internal Tuning Tune=new Tuning();
  internal string LiveArgs;
  public string FileName {get;set;}
  public int Context {get;set;}
  public Dictionary<string,int> Contexts {get;set;}
  public bool Heretic {get;set;}
  public string AdapterPath {get;set;}
 }
 class Weight {
  public string FileName {get;set;}
  public string Label {get;set;}
 }
 Options saved,runningOptions;
 string prefsText;
 readonly DispatcherTimer editDelay=new DispatcherTimer{Interval=TimeSpan.FromMilliseconds(450)};
 bool loading,checking,running;
 int pid;
 string prefs;
 string adapter{get{return new[]{ModelsRoot}.Concat(destinations).SelectMany(x=>new[]{Path.Combine(x,"lora",lora),Path.Combine(x,lora)}).FirstOrDefault(File.Exists)??Path.Combine(ModelsRoot,"lora",lora);}}
 ComboBox weights,edition,context;
 readonly DispatcherTimer timer=new DispatcherTimer{Interval=TimeSpan.FromSeconds(5)};
 static readonly Regex shard=new Regex(@"-(\d{5})-of-(\d{5})\.gguf$",RegexOptions.IgnoreCase);
 string Absolute(string path){return Path.GetFullPath(Path.Combine(root,path));}
 static string Short(string path){return Path.GetFileNameWithoutExtension(shard.Replace(path,".gguf"));}
 static string First(string path,bool verify){
  var m=shard.Match(path);
  if(!m.Success)return path;
  int count=int.Parse(m.Groups[2].Value);
  string stem=path.Substring(0,m.Index);
  if(count<1||count>4096)throw new Exception("分片数量无效。");
  string first=stem+"-00001-of-"+count.ToString("D5")+".gguf";
  if(verify)for(int i=1;i<=count;i++){
   string part=stem+"-"+i.ToString("D5")+"-of-"+count.ToString("D5")+".gguf";
   if(!File.Exists(part))throw new Exception("缺少模型分片 "+Path.GetFileName(part));
  }
  return first;
 }
 static bool IsLoraFile(string path){return Regex.IsMatch(path,@"[\\/](?:adapters|lora)[\\/]",RegexOptions.IgnoreCase)||Regex.IsMatch(Path.GetFileName(path),@"(^|[-_. ])(lora|adapter)([-_. ]|$)",RegexOptions.IgnoreCase);}
 static bool Auxiliary(string path){return IsLoraFile(path)|| Regex.IsMatch(Path.GetFileName(path),@"(^|[-_. ])(mmproj|lora|mtp|adapter|projector)([-_. ]|$)",RegexOptions.IgnoreCase);}
 Weight Add(string path){
  path=First(Absolute(path),false);
  var item=weights.Items.Cast<Weight>().FirstOrDefault(t=>String.Equals(t.FileName,path,StringComparison.OrdinalIgnoreCase));
  if(item!=null)return item;
  item=new Weight{FileName=path,Label=Short(path)};
  if(weights.Items.Cast<Weight>().Any(x=>x.Label==item.Label))item.Label+="  ·  "+Path.GetFileName(Path.GetDirectoryName(path));
  weights.Items.Add(item);return item;
 }
 bool Compatible(string path){return path!=null&&Path.GetFileName(path).Equals(qwen,StringComparison.OrdinalIgnoreCase)&&File.Exists(adapter);}
 string SelectedAdapter(){
  var item=edition.SelectedItem as ComboBoxItem;return item==null?null:item.Tag as string;
 }
 void SyncEdition(){
  string chosen=SelectedAdapter();bool wasLoading=loading;loading=true;
  int index=edition.SelectedIndex;
  while(edition.Items.Count>2)edition.Items.RemoveAt(2);
  foreach(var entry in Inventory().Where(x=>x.Kind=="LoRA"&&!x.Unfinished&&!SamePath.Equals(x.Key,adapter))){
   var item=new ComboBoxItem{Content=entry.Title,Tag=entry.Key,ToolTip=entry.Key};
   edition.Items.Add(item);
   if(SamePath.Equals(chosen,entry.Key))edition.SelectedItem=item;
  }
  if(index>1&&edition.SelectedIndex<2)edition.SelectedIndex=0;
  loading=wasLoading;
  var f=weights.SelectedItem as Weight;
  bool ok=f!=null&&Compatible(f.FileName);
  weights.ToolTip=f==null?"选择 GGUF 文件":f.FileName;
  UI<ComboBoxItem>("Heretic").IsEnabled=ok;
  if(!ok&&edition.SelectedIndex==1)edition.SelectedIndex=0;
  edition.ToolTip="去锁版使用配套的 Heretic v3。其他 LoRA 需自行确认与主模型匹配。";
 }
 Options Current(){
  var f=weights.SelectedItem as Weight;
  return new Options{Tune=ReadTuning(f==null?null:f.FileName),FileName=f==null?null:f.FileName,Context=Tokens(context.Text),AdapterPath=SelectedAdapter(),Heretic=edition.SelectedIndex==1};
 }
 static bool SameOptions(Options a,Options b){
  return a!=null&&b!=null&&SamePath.Equals(a.FileName,b.FileName)&&SamePath.Equals(a.AdapterPath,b.AdapterPath)&&a.Context==b.Context&&a.Heretic==b.Heretic;
 }
 bool SaveOptions(){
  editDelay.Stop();
  if(loading||busy)return false;
  var next=Current();
  if(next.FileName==null){Hint();return false;}
  string problem=ContextError(next.Context,contextLimit);
  if(problem!=null){Message(problem+" 已保留原设置。",true);return false;}
  if(!SameOptions(next,saved)||prefsText==null){
   try{Persist(next);saved=next;}
   catch(Exception ex){Record("设置",ex.Message,true);Reset();Message("模型设置未保存，已还原。"+ex.Message,true);return false;}
  }
  Hint();return true;
 }
 void ContextEdited(){
  if(loading||busy)return;
  editDelay.Stop();
  if(ContextError(Tokens(context.Text),contextLimit)!=null){Message(Warning()+" 已保留原设置。",true);return;}
  if(context.IsKeyboardFocusWithin&&!context.IsDropDownOpen)editDelay.Start();
  else SaveOptions();
 }
 void FinishContext(){
  if(loading||busy||contextFile==null)return;
  if(ContextError(Tokens(context.Text),contextLimit)!=null){
   editDelay.Stop();SyncContext(true);Message("上下文长度无效，已还原为 "+context.Text+"。",true);
  }else if(editDelay.IsEnabled)SaveOptions();
 }
 void Reset(){
  editDelay.Stop();loading=true;weights.SelectedItem=CanSelect(saved.FileName)?Add(saved.FileName):weights.Items.Cast<Weight>().FirstOrDefault();SyncEdition();
  bool match=weights.SelectedItem!=null&&SamePath.Equals(((Weight)weights.SelectedItem).FileName,saved.FileName);
  edition.SelectedIndex=match&&saved.Heretic&&Compatible(saved.FileName)?1:0;
  if(match&&saved.AdapterPath!=null)foreach(ComboBoxItem item in edition.Items)if(SamePath.Equals(item.Tag as string,saved.AdapterPath))edition.SelectedItem=item;
  SyncContext(true);Select(active.Keys);loading=false;Hint();
 }
 string Warning(){
  if(contextFile!=null){
   int value=Tokens(context.Text);
   string problem=ContextError(value,contextLimit);
   if(problem!=null)return problem;
   if(value>=262144)return "超长上下文会显著增加内存和显存用量，可能无法加载。建议从 32K 逐档测试。";
   if(contextLimit==0)return "未识别模型上限，请核对模型说明后再启动。";
  }
  if(SelectedAdapter()!=null)return "仅加载与主模型匹配的 LoRA。加载失败会尝试恢复上一个服务。";
  if(context!=null&&Tokens(context.Text)>32768)return "超过 32K 会增加内存占用，模型可能加载失败。";
  return running?"设置自动保存，重启服务后生效。重启会中断当前生成。":"模型、版本、上下文和 MCP 选择自动保存，下次启动服务时生效。";
 }
 void State(string status){
  Text("State").Text=status;
  if(trayIcon!=null)trayIcon.Text="本地模型管理器 · "+status;
  UI<System.Windows.Shapes.Ellipse>("Light").Fill=Ink(status=="服务运行中"?"#52DFBB":status=="已停止"?"#92ACB3":"#F5BB65");
  var live=runningOptions;
  Text("Model").Text=running&&live!=null?"运行中  ·  "+Short(live.FileName)+"   /   "+(live.Heretic?"去锁版":live.AdapterPath!=null?"自选 LoRA":"原版")+"   /   "+Length(live.Context)+(SameOptions(live,saved)?"":"   ·   新设置待重启"):"选择模型与工具，启动本地推理服务。";

 }
 void Lock(bool on){
  UI<DockPanel>("PresetBar").IsEnabled=!on;
  busy=on;UI<StackPanel>("Nav").IsEnabled=!on;
  UI<UniformGrid>("Cards").IsEnabled=UI<StackPanel>("Actions").IsEnabled=UI<Grid>("Settings").IsEnabled=Btn("Save").IsEnabled=!on;
  Btn("Chat").IsEnabled=!on;Btn("Stop").IsEnabled=running&&!on;
  UI<ProgressBar>("Progress").Visibility=on?Visibility.Visible:Visibility.Collapsed;
  Btn("Save").Content=on?"请稍候…":running?"重启服务":"启动服务";
 }
 static string Arg(string args,string key){
  var m=Regex.Match(args,"(?:^|\\s)"+Regex.Escape(key)+"\\s+(?:\"([^\"]+)\"|(\\S+))");
  return m.Groups[1].Success?m.Groups[1].Value:m.Groups[2].Value;
 }
 Options FromProcess(Service svc){
  string arg=Arg(svc.Arguments,"--lora");string file=arg==""?null:Absolute(arg);bool known=SamePath.Equals(file,adapter);
  return new Options{LiveArgs=svc.Arguments,FileName=Absolute(Arg(svc.Arguments,"-m")),Heretic=known,AdapterPath=known?null:file,Context=Tokens(Arg(svc.Arguments,"-c"))};
 }
 void Setup(){
  prefs=SettingFile("manager.json");LoadDestinations();LoadSources();
  weights=UI<ComboBox>("Weights");edition=UI<ComboBox>("Edition");context=UI<ComboBox>("Context");
  ReloadWeights(Inventory());
  saved=new Options{FileName=Absolute(@"models\"+qwen),Context=32768};
  if(File.Exists(prefs)){
   prefsText=File.ReadAllText(prefs);
   try{var loaded=json.Deserialize<Options>(prefsText);if(loaded!=null&&!String.IsNullOrEmpty(loaded.FileName)&&loaded.Context>0)saved=loaded;}catch(ArgumentException){}
  }
  if(saved.Contexts!=null)foreach(var kv in saved.Contexts)remembered[kv.Key]=kv.Value;
  remembered[saved.FileName]=saved.Context;
  weights.SelectionChanged+=(s,e)=>{
   if(loading||busy)return;
   editDelay.Stop();
   loading=true;
   try{edition.SelectedIndex=0;SyncEdition();SyncContext();}
   finally{loading=false;}
   SaveOptions();
  };
  edition.SelectionChanged+=(s,e)=>{if(!loading&&!busy)SaveOptions();};
  editDelay.Tick+=(s,e)=>SaveOptions();
  context.LostKeyboardFocus+=(s,e)=>{if(!context.IsKeyboardFocusWithin&&!context.IsDropDownOpen)FinishContext();};
  context.DropDownClosed+=(s,e)=>FinishContext();
  context.KeyDown+=(s,e)=>{if(e.Key==System.Windows.Input.Key.Enter)FinishContext();};
  System.ComponentModel.DependencyPropertyDescriptor.FromProperty(ComboBox.TextProperty,typeof(ComboBox)).AddValueChanged(context,(s,e)=>ContextEdited());
  Btn("Browse").Click+=(s,e)=>{
   var dlg=new Microsoft.Win32.OpenFileDialog{Filter="GGUF 模型|*.gguf",InitialDirectory=ModelsRoot,Title="选择本地模型"};
   if(dlg.ShowDialog(w)!=true)return;
   try{ValidateFile(dlg.FileName);weights.SelectedItem=Add(dlg.FileName);}
   catch(Exception ex){Message(ex.Message,true);}
  };
  Btn("CopyApi").Click+=(s,e)=>{try{Clipboard.SetText(url+"v1");Message("已复制 "+url+"v1");}catch(Exception ex){Message(ex.Message,true);}};
  Btn("Save").Click+=(s,e)=>Run(false);Btn("Stop").Click+=(s,e)=>Run(true);
  SetupStartup();SetupMaintenance();InitGuard();SetupNavigation();SetupExtras();BudgetInit();
  w.Closing+=(s,e)=>{if(busy)e.Cancel=true;else if(editDelay.IsEnabled&&!SaveOptions())e.Cancel=true;};
  w.Height=Math.Min(w.Height,SystemParameters.WorkArea.Height-20);w.Width=Math.Min(w.Width,SystemParameters.WorkArea.Width-20);
  Reset();State("正在检查");Lock(true);
  w.Loaded+=OnManagerLoaded;
  timer.Tick+=async(s,e)=>{if(!busy&&!checking){await Refresh(false);await PollGame();PollIdle();await PollPressure();await TrimCache();}};
 }
 async Task Refresh(bool initial, bool force=false){
  checking=true;
  try{
   var result=await Task.Run(()=>{var service=Existing();return Tuple.Create(service,service!=null&&Healthy());});
   if(!initial&&busy&&!force)return;
   var svc=result.Item1;int id=svc==null?0:svc.Process.Id;
   bool change=initial||pid!=id;
   if(change){
    running=svc!=null;pid=id;
    runningOptions=running?FromProcess(svc):null;
    latestRequest=null;if(performance!=null)performance.UpdateRequest();
    if(running&&gameResume!=null)SetGameResume(null);
    Update();if(initial)Message(Warning());
   }
   if(running&&result.Item2)MeasureWhenReady();
   SyncChat(running&&result.Item2);
   State(running?(result.Item2?"服务运行中":"加载中"):"已停止");
   Lock(false);
  }catch(Exception ex){if(initial||!busy||force){SyncChat(false);State("状态异常");Message(ex.Message,true);Lock(false);}}
  finally{checking=false;}
 }
 void ValidateFile(string path){
  if(String.IsNullOrEmpty(path)||Auxiliary(path))throw new Exception("请选择主模型文件，不能使用适配器。");
  path=First(path,true);
  if(!File.Exists(path))throw new Exception("未找到模型，请重新选择 GGUF 文件。");
  using(var br=new BinaryReader(File.OpenRead(path)))if(br.ReadUInt32()!=0x46554747)throw new Exception("文件不是有效的 GGUF 模型。");
 }
 string Alias(Options o){return (Compatible(o.FileName)?"Qwen4-35B-A3B":Short(o.FileName))+(o.Heretic?"-Heretic-v3":o.AdapterPath!=null?"-LoRA":"");}
 string Arguments(Options o,bool bench=false){
  if(!File.Exists(exe))throw new Exception("请先在运行环境中安装 llama.cpp 和 CUDA 运行库。");
  ValidateFile(o.FileName);
  string extra=o.Heretic?adapter:o.AdapterPath;
  if(extra!=null&&(!IsLoraFile(extra)||!File.Exists(extra)))throw new Exception("LoRA 文件不可用。");
  string problem=ContextError(o.Context,GgufContext.Read(o.FileName));
  if(problem!=null)throw new Exception(problem);
  if(o.Heretic&&!Compatible(o.FileName))throw new Exception("此模型缺少匹配的 LoRA。");
  string tail=o.Tune.Apply(LaunchTemplate());
  if(!Regex.IsMatch(tail,@"(?:^|\s)--metrics(?:\s|$)"))tail+=" --metrics";
  tail=Regex.Replace(tail,@" -c \d+ "," -c "+o.Context+" ");
  if(bench)tail=Regex.Replace(tail,@"--mcp-servers-config\s+\S+","");else tail+=CacheArgs(o,extra);
  return "-m \""+o.FileName+"\" --alias \""+Alias(o)+"\" "+tail.Replace("%EXTRA%",extra!=null?"--lora \""+extra+"\"":"");
 }
 void Verify(Options o){
  var props=json.Deserialize<Map>(Get("props"));
  if(Convert.ToInt32(((Map)props["default_generation_settings"])["n_ctx"])!=o.Context)throw new Exception("实际上下文与设置不一致。");
  if(!Absolute((string)props["model_path"]).Equals(o.FileName,StringComparison.OrdinalIgnoreCase))throw new Exception("实际模型路径与所选文件不一致。");
 }
 void Persist(Options o){
  o.Contexts=new Dictionary<string,int>(remembered,StringComparer.OrdinalIgnoreCase);
  o.Contexts[o.FileName]=o.Context;
  string next=json.Serialize(o);
  if((File.Exists(prefs)?File.ReadAllText(prefs):null)!=prefsText)throw new IOException("配置已被其他程序修改，请重新打开管理器。");
  if(prefsText==null){
   string temp=prefs+"."+Guid.NewGuid().ToString("N")+".tmp";
   try{File.WriteAllText(temp,next,utf);File.Move(temp,prefs);}
   finally{if(File.Exists(temp))File.Delete(temp);}
  }else ReplaceConfig(prefs,next,null);
  prefsText=next;
  remembered[o.FileName]=o.Context;
 }
 void Apply(string[] keys,Options chosen){
  var old=Existing();string args=Arguments(chosen);Preflight(chosen,old!=null);
  if((old==null?0:old.Process.Id)!=pid)throw new Exception("服务状态已改变，请稍后重试。");
  if(File.ReadAllText(config)!=original||File.ReadAllText(catalogPath)!=source)throw new Exception("配置已被其他程序修改，请重新打开管理器。");
  if(!new HashSet<string>(active.Keys).SetEquals(keys))throw new Exception("MCP 选择与已保存配置不一致，请重新打开管理器。");
  // A running service may still use the selection from before auto-save.
  var previous=old==null?null:LoadedTools();
  string rollback=original;
  if(previous!=null&&!previous.SetEquals(keys)){
   var previousDoc=new Map(doc);
   previousDoc["mcpServers"]=previous.ToDictionary(k=>k,k=>catalog[k]);
   rollback=json.Serialize(previousDoc);
  }
  bool stopped=false,started=false;
  try{
   if(old!=null){Report("正在停止当前服务…");Stop(old.Process);stopped=true;}
   Report("正在启动服务…");Start(args,keys,chosen);started=true;
  }catch(Exception ex){
   Report("启动未完成，正在恢复之前的配置…");
   try{
    if(started){var failed=Existing();if(failed!=null)Stop(failed.Process);}
    if(stopped){
     if(rollback==original)Start(old.Arguments,previous.ToArray(),FromProcess(old));
     else{
      if(File.ReadAllText(config)!=original)throw new IOException("MCP 配置已更改，取消恢复。");
      ReplaceConfig(config,rollback,null);
      try{Start(old.Arguments,previous.ToArray(),FromProcess(old));}
      finally{if(File.ReadAllText(config)==rollback)ReplaceConfig(config,original,null);}
     }
    }
   }catch(Exception recovery){throw new Exception(ex.Message+" 恢复异常："+recovery.Message+" 请检查 mcp.json.bak。");}
   throw new Exception(ex.Message+" 已保留原配置。");
  }
 }
 async void Run(bool stop,bool forGame=false){
  if(busy)return;
  SetGameResume(null);
  bool remember=stop&&forGame&&maintenance.ResumeAfterGame&&maintenance.StopOnGame;
  Options stoppedModel=null;
  if(!stop&&!SaveOptions()){RestoreManager();return;}
  var keys=Selected();var chosen=Current();Lock(true);State(stop?"正在停止":"正在应用");
  Record("服务",stop?"请求停止服务。":"请求启动 "+Short(chosen.FileName)+" · "+Length(chosen.Context)+" · "+keys.Length+" 项 MCP");
  Message(stop?"正在停止本地服务…":"正在检查模型和配置…");
  string message;bool failed=false;
  try{
   await Task.Run(()=>{
    if(stop){
     var old=Existing();
     if(old!=null){
      if(pid!=old.Process.Id)throw new Exception("服务已变化，请重试。");
      var snapshot=remember?FromProcess(old):null;
      if(Stop(old.Process))stoppedModel=snapshot;
     }
    }
    else Apply(keys,chosen);
   });
   if(stoppedModel!=null&&maintenance.StopOnGame&&maintenance.ResumeAfterGame)SetGameResume(stoppedModel);
   message=gameResume!=null?"已为游戏停止模型，全部游戏退出后将自动恢复。":stop?"服务已停止，模型资源已释放。":"服务已就绪，已启用 "+keys.Length+" 项 MCP。可打开内置聊天。";
  }catch(Exception ex){
   failed=true;message=ex.Message;
   if(!stop&&Regex.IsMatch(message,"内存|显存|加载|超时|服务提前退出|out of memory|allocat",RegexOptions.IgnoreCase))
    message+=" 建议尝试 "+Length(SmallerContext(chosen.Context))+" 上下文、自动 GPU 层数和 Q4 KV，或换用更小的模型。";
  }
  if(stop||failed)await Refresh(false,true);else await Refresh(true);Lock(false);Message(message,failed);Record("服务",message,failed);
  if(failed&&!w.IsVisible)TrayPage("Home");
 }
}



