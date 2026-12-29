using System;
using System.Linq;
using System.Diagnostics;
using System.Collections.Generic;
using System.IO;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Text.RegularExpressions;

partial class Picker {
 string latestRequest;
 void ReportRequest(int[] stats){
  if(stats==null||stats.Length!=10||stats.Any(x=>x< -1||x>86400000))return;
  Func<int,string> time=i=>stats[i]<0?"—":(stats[i]/1000.0).ToString("0.00")+" s";
  int input=stats[5],cached=stats[6],output=stats[7],window=stats[8];
  string cache=input>0&&cached>=0&&cached<=input?String.Format("{0:N0} / {1:N0}（{2:0.#}%）",cached,input,100.0*cached/input):"—";
  string context=input>=0&&output>=0&&window>0?String.Format("{0:N0} / {1:N0}，余 {2:N0}",input+output,window,Math.Max(0,window-input-output)):"—";
  latestRequest=DateTime.Now.ToString("HH:mm:ss")+"    总耗时 "+time(0)+"    首个输出 "+time(1)+"    输入处理 "+time(2)+"    生成 "+time(9)+
    "\n思考约 "+time(3)+"    正文约 "+time(4)+"    提示缓存命中 "+cache+"\n上下文 "+context+" tokens";
  if(performance!=null)performance.UpdateRequest();
 }

 class CacheInfo {
  public string Model{get;set;}
  public string Adapter{get;set;}
  public string Engine{get;set;}
  public int Context{get;set;}
  public string ModelId{get;set;}
  public string AdapterId{get;set;}
  public DateTime Used{get;set;}
 }
 class CacheGroup {
  public string Key;
  public CacheInfo Info;
  public DateTime Used;
  public bool Active,Stale;
  public long Bytes;
  public FileInfo[] Files;
  public string Title{get{return Info==null?"未识别 · "+Key.Substring(0,10):Short(Info.Model)+" · "+Length(Info.Context)+(Info.Adapter==null?" · 原版":" · "+Short(Info.Adapter));}}
 }
 string CacheMeta(string key){return SettingFile(@"cache-groups\"+key+".json");}
 static string GroupKey(string identity){
  using(var hash=System.Security.Cryptography.SHA256.Create())
   return BitConverter.ToString(hash.ComputeHash(utf.GetBytes(identity)),0,16).Replace("-","").ToLowerInvariant();
 }
 CacheInfo Describe(string model,string extra,int ctx){
  return new CacheInfo{Model=model,Adapter=extra,Context=ctx,ModelId=CacheIdentity(model),AdapterId=CacheIdentity(extra),Engine=CacheIdentity(exe)};
 }
 void RememberCache(string key,CacheInfo info){
  try{SaveResourceFile(CacheMeta(key),info);}catch(Exception e){Record("缓存","分组信息未保存："+e.Message,true);}
 }
 static bool Linked(FileSystemInfo file){return (file.Attributes&FileAttributes.ReparsePoint)!=0;}
 static bool CachePayload(FileInfo f){
  return !Linked(f)&&Regex.IsMatch(f.Name,@"^[0-9a-f]{16}-[0-9a-f]{32}\.cache$",RegexOptions.IgnoreCase);
 }
 List<CacheGroup> CacheGroups(bool identify){
  var groups=new List<CacheGroup>();
  var rootDir=new DirectoryInfo(CacheRoot);
  if(!rootDir.Exists)return groups;
  if(Linked(rootDir)||Linked(rootDir.Parent))throw new IOException("缓存目录为链接，已跳过。");
  var svc=Existing();
  string live=svc==null?"":Arg(svc.Arguments,"--cache-disk");
  foreach(var dir in rootDir.GetDirectories()){
   if(Linked(dir)||!Regex.IsMatch(dir.Name,"^[0-9a-f]{32}$"))continue;
   var files=dir.GetFiles("*.cache").Where(CachePayload).ToArray();
   if(files.Length==0)continue;
   var g=new CacheGroup{Key=dir.Name,Files=files,Bytes=files.Sum(f=>f.Length),Used=files.Max(f=>f.LastWriteTimeUtc),
    Active=live!=""&&SamePath.Equals(dir.FullName,Absolute(live))};
   string meta=CacheMeta(g.Key);
   if(File.Exists(meta))try{
    var info=json.Deserialize<CacheInfo>(File.ReadAllText(meta));
    if(info!=null&&!String.IsNullOrEmpty(info.Model)&&info.Context>0){
     g.Info=info;if(info.Used>g.Used)g.Used=info.Used;
    }
   }catch(Exception){/* Unknown groups are never marked stale without metadata. */}
   groups.Add(g);
  }
  if(identify&&groups.Any(g=>g.Info==null)&&File.Exists(exe)){
   var unknown=groups.Where(g=>g.Info==null).ToDictionary(g=>g.Key);
   var items=Inventory();
   var adapters=items.Where(e=>e.Kind=="LoRA"&&!e.Unfinished).Select(e=>e.Key).Take(24).Concat(new string[]{null}).ToArray();
   foreach(var item in items.Where(e=>e.Ready)){
    string suffix="";
    try{suffix=TuneSuffix(new Options{FileName=item.Key,Tune=ReadTuning(item.Key)});}catch{}
    foreach(var extra in adapters){
     var info=Describe(item.Key,extra,0);
     string prefix=info.ModelId+"\n"+info.AdapterId+"\n"+info.Engine+"\n";
     for(int ctx=4096;ctx<=1048576;ctx*=2){
      CacheGroup g;
      if(unknown.TryGetValue(GroupKey(prefix+ctx),out g)||(suffix!=""&&unknown.TryGetValue(GroupKey(prefix+ctx+suffix),out g))){
       g.Info=Describe(item.Key,extra,ctx);g.Info.Used=g.Used;RememberCache(g.Key,g.Info);unknown.Remove(g.Key);
      }
     }
     if(unknown.Count==0)break;
    }
    if(unknown.Count==0)break;
   }
  }
  foreach(var g in groups.Where(x=>x.Info!=null)){
   var i=g.Info;
   g.Stale=!File.Exists(i.Model)||CacheIdentity(i.Model)!=i.ModelId||
    i.Adapter!=null&&(!File.Exists(i.Adapter)||CacheIdentity(i.Adapter)!=i.AdapterId)||
    File.Exists(exe)&&i.Engine!=CacheIdentity(exe);
  }
  return groups.OrderByDescending(x=>x.Used).ToList();
 }
 // Restrict cleanup to known cache payloads within the exact group. Leave locks,
 // directories and unrelated files alone, even when the model has been removed.
 long CleanCache(IEnumerable<CacheGroup> selected){
  var svc=Existing();
  string activePath=svc==null?"":Arg(svc.Arguments,"--cache-disk");
  long bytes=0;
  foreach(var g in selected){
   var dir=new DirectoryInfo(Path.Combine(CacheRoot,g.Key));
   if(!Regex.IsMatch(g.Key,"^[0-9a-f]{32}$")||g.Active||!dir.Exists||Linked(dir)||Linked(dir.Parent)||Linked(dir.Parent.Parent)||
      activePath!=""&&SamePath.Equals(Absolute(activePath),dir.FullName))continue;
   foreach(var file in g.Files){
    long len=file.Length;var stamp=file.LastWriteTimeUtc;
    file.Refresh();
    if(file.Exists&&CachePayload(file)&&SamePath.Equals(file.DirectoryName,dir.FullName)&&file.Length==len&&file.LastWriteTimeUtc==stamp){
     File.Delete(file.FullName);bytes+=len;
    }
   }
  }
  return bytes;
 }
 static List<CacheGroup> Evictions(List<CacheGroup> groups,long limit){
  long total=groups.Sum(g=>g.Bytes);
  var result=new List<CacheGroup>();
  foreach(var g in groups.Where(g=>!g.Active&&g.Info!=null).OrderBy(g=>g.Used)){
   if(total<=limit)break;
   result.Add(g);total-=g.Bytes;
  }
  return result;
 }
 readonly Stopwatch cacheClock=new Stopwatch();
 bool cleaning;
 async Task TrimCache(){
  if(cleaning||busy||shutdown||cacheClock.IsRunning&&cacheClock.Elapsed.TotalSeconds<60)return;
  cacheClock.Restart();
  try{
   int cap=ReadCache().TotalGiB;
   if(cap<=0)return;
   cleaning=true;
   var groups=await Task.Run(()=>CacheGroups(false));
   if(busy||shutdown||ReadCache().TotalGiB!=cap)return;
   var evict=Evictions(groups,(long)cap<<30);
   if(evict.Count>0)Record("缓存","已按总量上限清理 "+Format(CleanCache(evict)));
  }catch(Exception ex){Record("缓存","自动清理跳过："+ex.Message,true);}
  finally{cleaning=false;}
 }
 void BindCacheList(UserControl view,Action<string> notice,Action<string> error){
  var area=(StackPanel)view.FindName("CacheRows");
  var summary=(TextBlock)view.FindName("CacheSummary");
  var clear=(Button)view.FindName("CleanStale");
  var refresh=(Button)view.FindName("RefreshCache");
  var confirm=(StackPanel)view.FindName("ConfirmCache");
  var prompt=(TextBlock)view.FindName("CachePrompt");
  var panel=(Expander)view.FindName("CachePanel");
  List<CacheGroup> pending=null;
  Action<List<CacheGroup>> ask=groups=>{
   pending=groups;
   prompt.Text="永久清理 "+groups.Count+" 组提示词缓存（"+Format(groups.Sum(g=>g.Bytes))+"）？仅删除缓存文件。";
   confirm.Visibility=Visibility.Visible;confirm.BringIntoView();
  };
  bool loadingGroups=false;
  Action load=async ()=>{
   if(loadingGroups||!panel.IsExpanded)return;
   loadingGroups=true;refresh.IsEnabled=clear.IsEnabled=false;area.Children.Clear();
   pending=null;confirm.Visibility=Visibility.Collapsed;summary.Text="正在统计缓存…";
   try{
    var groups=await Task.Run(()=>CacheGroups(true));
    var stale=groups.Where(g=>g.Stale&&!g.Active).ToList();
    var total=groups.Sum(g=>g.Bytes);
    int cap=ReadCache().TotalGiB;
    summary.Text=groups.Count+" 组 · "+Format(total)+" · 失效 "+stale.Count+(cap>0&&total>((long)cap<<30)?" · 超出上限，使用中及未识别的组受保护":"");
    foreach(var g in groups){
     var row=new DockPanel{Margin=new Thickness(0,5,0,5)};
     var action=new Button{Content=g.Active?"使用中":"清理",IsEnabled=!g.Active,Padding=new Thickness(10,4,10,4),VerticalAlignment=VerticalAlignment.Center};
     action.Click+=(s,e)=>ask(new List<CacheGroup>{g});
     DockPanel.SetDock(action,Dock.Right);row.Children.Add(action);
     var label=new TextBlock{Text=g.Title+(g.Stale?" · 已失效":"")+"\n"+Format(g.Bytes)+"   ·   最近使用或写入 "+g.Used.ToLocalTime().ToString("yyyy-MM-dd HH:mm"),TextWrapping=TextWrapping.Wrap,ToolTip=g.Key};
     row.Children.Add(label);area.Children.Add(row);
    }
    clear.Tag=stale;clear.IsEnabled=stale.Count>0;
   }catch(Exception ex){summary.Text="统计失败 · "+ex.Message;}
   finally{loadingGroups=false;refresh.IsEnabled=true;}
  };
  clear.Click+=(s,e)=>ask((List<CacheGroup>)clear.Tag);
  ((Button)view.FindName("CancelCache")).Click+=(s,e)=>{pending=null;confirm.Visibility=Visibility.Collapsed;};
  ((Button)view.FindName("DeleteCache")).Click+=(s,e)=>{
   if(pending==null||busy||cleaning)return;
   try{notice("已清理 "+Format(CleanCache(pending))+"。使用中或内容已变化的文件已跳过。");}
   catch(Exception ex){error(ex.Message);}
   load();
  };
  refresh.Click+=(s,e)=>load();panel.Expanded+=(s,e)=>load();
  view.IsVisibleChanged+=(s,e)=>{if(view.IsVisible)load();};
 }

 class GuardOptions {
  public bool Enabled{get;set;}
  public bool Reduce{get;set;}
  public int Ram{get;set;}
  public int Gpu{get;set;}
  public int Paging{get;set;}
  public GuardOptions(){Enabled=true;Ram=95;Gpu=98;Paging=2048;}
  public bool Valid(){return Ram>=50&&Ram<=100&&Gpu>=50&&Gpu<=100&&Paging>=1&&Paging<=1000000;}
 }
 GuardOptions guard=new GuardOptions();
 string GuardFile{get{return SettingFile("pressure.json");}}
 Performance.Sample priorPressure;
 int highRam,highGpu,highPaging,pressurePid,adjustedPid;
 bool samplingGuard;
 string pressureMessage="";
 void InitGuard(){
  try{
   if(!File.Exists(GuardFile))return;
   var savedGuard=json.Deserialize<GuardOptions>(File.ReadAllText(GuardFile));
   if(savedGuard!=null&&savedGuard.Valid())guard=savedGuard;
  }catch(Exception ex){Record("资源保护",ex.Message,true);}
 }
 void BindGuard(UserControl view,Action<string> notice,Action<string> error){
  var enable=(CheckBox)view.FindName("GuardEnabled");var reduce=(CheckBox)view.FindName("GuardReduce");
  var ram=(TextBox)view.FindName("GuardRam");var gpu=(TextBox)view.FindName("GuardGpu");var pages=(TextBox)view.FindName("GuardPaging");
  bool syncing=false;
  Action sync=()=>{
   syncing=true;enable.IsChecked=guard.Enabled;reduce.IsChecked=guard.Reduce;
   reduce.IsEnabled=ram.IsEnabled=gpu.IsEnabled=pages.IsEnabled=guard.Enabled;
   ram.Text=guard.Ram.ToString();gpu.Text=guard.Gpu.ToString();pages.Text=guard.Paging.ToString();syncing=false;
  };
  sync();
  Action save=()=>{
   if(syncing)return;
   try{
    int r,g,p;
    if(!int.TryParse(ram.Text,out r)||!int.TryParse(gpu.Text,out g)||!int.TryParse(pages.Text,out p))throw new Exception("请输入整数。");
    var next=new GuardOptions{Enabled=enable.IsChecked==true,Reduce=reduce.IsChecked==true,Ram=r,Gpu=g,Paging=p};
    if(!next.Valid())throw new Exception("占用率范围 50–100%，换页阈值范围 1–1000000 页/秒。");
    SaveResourceFile(GuardFile,next);guard=next;ResetPressure();notice("资源保护设置已保存。");
   }catch(Exception ex){error(ex.Message);}
   sync();
  };
  foreach(var c in new[]{enable,reduce}){c.Checked+=(s,e)=>save();c.Unchecked+=(s,e)=>save();}
  foreach(var box in new[]{ram,gpu,pages}){
   box.LostKeyboardFocus+=(s,e)=>save();
   box.KeyDown+=(s,e)=>{if(e.Key==System.Windows.Input.Key.Enter){save();e.Handled=true;}};
  }
 }
 void Pressure(string message){
  if(pressureMessage==message)return;
  pressureMessage=message;
  foreach(var label in new[]{Text("Pressure"),performance==null?null:(TextBlock)performance.view.FindName("PressureNote")}){
   if(label==null)continue;
   label.Text=message;label.Visibility=message==""?Visibility.Collapsed:Visibility.Visible;
  }
  if(message=="")return;
  Record("资源保护",message);
  if(HasTray&&!w.IsVisible)trayIcon.ShowBalloonTip(5000,"资源保护",message,System.Windows.Forms.ToolTipIcon.Warning);
 }
 void ResetPressure(){
  priorPressure=null;highRam=highGpu=highPaging=0;Pressure("");
 }
 static double PageRate(Performance.Sample a,Performance.Sample b){
  if(a==null||a.pageTime<=0||b.pageTime<=a.pageTime||b.pageTime-a.pageTime>15||a.pagesIn>b.pagesIn||a.pagesOut>b.pagesOut)return -1;
  return (b.pagesIn-a.pagesIn+b.pagesOut-a.pagesOut)/(b.pageTime-a.pageTime);
 }
 static int CountHigh(int previous,bool high){return high?Math.Min(3,previous+1):0;}
 static string PressureAdvice(int ram,int gpu,int pages){
  return (ram>=3?"内存紧张。":"")+(gpu>=3?"显存紧张。":"")+(pages>=3?"换页频繁。":"");
 }
 static int SmallerContext(int context){return context>4096?Math.Max(4096,context/2):context;}
 async Task PollPressure(){
  if(samplingGuard||shutdown||busy||checking)return;
  if(!guard.Enabled||!running||!chatReady||pid==0){ResetPressure();return;}
  samplingGuard=true;
  int id=pid;var policy=guard;
  try{
   if(pressurePid!=id){pressurePid=id;ResetPressure();}
   var hw=await Task.Run(()=>{
    var sample=new Performance.Sample();sample.Hardware();
    Performance.ReadMemoryCounters(sample);return sample;
   });
   if(shutdown||busy||checking||pid!=id||guard!=policy)return;
   double rate=PageRate(priorPressure,hw);
   if(priorPressure!=null&&(DateTime.UtcNow-lastPressureSample).TotalSeconds>15)ResetPressure();
   lastPressureSample=DateTime.UtcNow;
   priorPressure=hw;
   highRam=CountHigh(highRam,hw.ram>0&&100*(hw.ram-hw.available)>=guard.Ram*hw.ram);
   highGpu=CountHigh(highGpu,hw.vram>0&&100*(hw.vused+hw.reserved)>=guard.Gpu*hw.vram);
   highPaging=CountHigh(highPaging,rate>=guard.Paging);
   string reason=PressureAdvice(highRam,highGpu,highPaging);
   if(reason==""){Pressure("");return;}
   bool gpuOnly=highGpu>=3&&highRam<3&&highPaging<3;
   string advice=gpuOnly?"可减少 GPU 层数或缩短上下文。":"建议缩短上下文或使用更小的模型。";
   if(!guard.Reduce||adjustedPid==id||runningOptions==null||maintenance.StopOnGame&&handledGames.Count>0){Pressure(reason+advice);return;}
   var live=runningOptions;
   int smaller=SmallerContext(live.Context);
   int layers=Tokens(Arg(live.LiveArgs,"-ngl"));
   bool cutLayers=gpuOnly&&layers>0&&layers<999&&hw.available>4;
   if(!cutLayers&&smaller==live.Context){Pressure(reason+advice);return;}
   Pressure(reason+"等待服务空闲后临时降档。");
   var quiet=await Task.Run(()=>IdleSample());
   if(!Quiet(quiet)||shutdown||busy||checking||pid!=id||guard!=policy)return;
   await ReduceLoad(live,cutLayers?live.Context:smaller,cutLayers?Math.Max(0,layers-Math.Max(1,layers/5)):-1,id,quiet);
  }catch(Exception ex){Record("资源保护",ex.Message,true);}
  finally{samplingGuard=false;}
 }
 DateTime lastPressureSample;
 async Task ReduceLoad(Options live,int ctx,int layers,int id,Performance.Sample before){
  Lock(true);State("正在降档");
  string outcome="";bool failed=false,attempted=false;
  try{
   var keys=active.Keys.ToArray();
   await Task.Run(()=>{
    var svc=Existing();
    if(svc==null||svc.Process.Id!=id||svc.Arguments!=live.LiveArgs)return;
    if(File.ReadAllText(config)!=original||!LoadedTools().SetEquals(keys))throw new IOException("MCP 配置已变化，跳过自动降档。");
    var next=FromProcess(svc);
    next.Context=ctx;
    string args=Regex.Replace(live.LiveArgs,@"(?<!\S)-c\s+\d+","-c "+ctx);
    if(layers>=0)args=Regex.Replace(args,@"(?<!\S)-ngl\s+\d+","-ngl "+layers);
    if(args==live.LiveArgs)throw new IOException("无法安全调整当前参数。");
    args=Regex.Replace(args,@"\s+--cache-disk(?:-max-size|-min-tokens)?\s+(""[^""]*""|\S+)","");
    next.LiveArgs=args;args+=CacheArgs(next,next.Heretic?adapter:next.AdapterPath);
    var check=IdleSample();
    if(!Quiet(check)||check.input!=before.input||check.tokens!=before.tokens)return;
    attempted=true;
    if(!Stop(svc.Process))throw new IOException("原服务已经退出。");
    try{Start(args,keys,next);}
    catch{Start(live.LiveArgs,keys,live);throw new IOException("降档启动失败，已恢复原服务。");}
    outcome="已临时调整"+(layers>=0?" GPU 层数至 "+layers:"上下文至 "+Length(ctx))+"。已保留原启动配置。";
   });
  }catch(Exception ex){failed=true;outcome=ex.Message;}
  await Refresh(false,true);Lock(false);
  if(attempted||failed)adjustedPid=pid;
  if(outcome!=""){Message(outcome,failed);Record("资源保护",outcome,failed);}
 }
 void Preflight(Options choice,bool restart){
  if(!guard.Enabled)return;
  try{
   var hw=new Performance.Sample();hw.Hardware();
   if(hw.ram<=0)return;
   if(restart)engineMemory.Read(this,hw,pid);
   var budget=new ResourceBudget(hw,restart);
   string extra=choice.Heretic?adapter:choice.AdapterPath;
   var peak=hw.vram>0?Calibration(ResourceKey(choice,hw.device),CalibrationRows(choice)):null;
   var load=peak??budget.Estimate(WeightSize(choice.FileName)+(extra==null?0:WeightSize(extra)),TunedCache(choice),LayerShare(choice));
   if(budget.Level(load)>0){
    string warning="启动前检查 · "+budget.Summary(load)+"。建议缩短上下文或改用更小的模型。";
    w.Dispatcher.Invoke(new Action(()=>Pressure(warning)));
   }
  }catch(Exception e){Record("资源保护","启动前检查跳过："+e.Message,true);}
 }
}
