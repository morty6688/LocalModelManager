using System;
using System.Linq;
using System.IO;
using System.Net;
using System.Net.NetworkInformation;
using System.Diagnostics;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Collections.Generic;
using System.Management;
using System.Web.Script.Serialization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Automation;
using System.Windows.Media;
using System.Windows.Markup;

using Map = System.Collections.Generic.Dictionary<string,object>;
using System.Text.RegularExpressions;
partial class Picker {
 const string url="http://127.0.0.1:18080/";
 static readonly Encoding utf=new UTF8Encoding(false);
 static readonly string[,] labels={
 {"context7","Context7","联网查询技术文档和示例"},
 {"filesystem","Filesystem","只读浏览项目文件"},
 {"git","Git","只读查看分支、提交和差异"},
 {"memory","Memory","在本地保存和更新记忆"},
 {"web","Web Search","DuckDuckGo 搜索和网页读取"},
 {"serena","Serena","分析、编辑代码，可执行命令"},
 {"github","GitHub","只读访问远程仓库，需认证"},
 {"playwright","Playwright","使用独立 Chrome 会话操作网页"},
 {"markitdown","MarkItDown","将文档和网页转换为 Markdown"},
 {"thinking","Sequential Thinking","分步整理复杂任务"}
 };
 string root,config,exe,catalogPath,original,source,configRoot;
 string SettingFile(string name){return Path.Combine(configRoot,name);}
 bool SharedConfig{get{return !SamePath.Equals(configRoot,root);}}
 string EnginePath{get{return Path.Combine(root,SharedConfig?@"engine\bin\llama-server.exe":@"bin\llama-server.exe");}}
 static string FinalFile(string path){
  if(String.IsNullOrEmpty(path)||!File.Exists(path))return path;
  using(var h=CreateFile(path,0,7,IntPtr.Zero,3,0,IntPtr.Zero)){
   if(h.IsInvalid)return path;
   var s=new StringBuilder(32768);
   uint n=GetFinalPathNameByHandle(h,s,32768,0);
   return n>0&&n<32768&&s.ToString().StartsWith(@"\\?\")?s.ToString(4,(int)n-4):path;
  }
 }
 bool IsEngine(string path){return SamePath.Equals(path,exe)||SamePath.Equals(FinalFile(path),FinalFile(EnginePath));}
 Window w; Map doc,active,catalog; bool busy;
 Dictionary<string,CheckBox> checks=new Dictionary<string,CheckBox>();
 JavaScriptSerializer json=new JavaScriptSerializer{MaxJsonLength=16777216};
 void SetupSidebar(){
  var col=(ColumnDefinition)w.FindName("NavColumn");
  var panel=UI<Border>("NavPanel");
  var nav=UI<StackPanel>("Nav");
  var grip=UI<Thumb>("NavResize");
  var toggle=Btn("NavToggle");
  int width=194;
  bool folded=false;
  string file=SettingFile("sidebar.json");
  try{
   if(File.Exists(file)){
    int value=json.Deserialize<int>(File.ReadAllText(file));
    if(value>=-340&&value<=340&&Math.Abs(value)>=168){width=Math.Abs(value);folded=value<0;}
   }
  }catch(Exception ex){Trace.WriteLine(ex);}
  Func<int> limit=()=>Math.Max(168,Math.Min(340,(int)w.ActualWidth-742));
  Func<bool> narrow=()=>restoreLayout!=null&&w.ActualWidth<935;
  Action resize=()=>col.Width=new GridLength(folded||narrow()?64:Math.Min(width,limit()));
  Action apply=()=>{
   bool compactNav=folded||narrow();
   grip.Visibility=narrow()?Visibility.Collapsed:Visibility.Visible;
   nav.Tag=compactNav?"compact":"full";
   panel.Padding=new Thickness(compactNav?10:12,26,folded?10:12,20);
   UI<TextBlock>("NavTitle").Visibility=UI<StackPanel>("NavInfo").Visibility=compactNav?Visibility.Collapsed:Visibility.Visible;
   UI<System.Windows.Shapes.Path>("NavGlyph").Data=Geometry.Parse(compactNav?"M1,1 H19 V17 H1 Z M7,1 V17 M11,5 L15,9 11,13":"M1,1 H19 V17 H1 Z M7,1 V17 M15,5 L11,9 15,13");
   toggle.ToolTip=compactNav?"展开主导航":"折叠主导航";
   AutomationProperties.SetName(toggle,(string)toggle.ToolTip);
   foreach(Button link in nav.Children)link.ToolTip=compactNav?link.Content:null;
   resize();
  };
  Action save=()=>{
   try{File.WriteAllText(SettingFile("sidebar.json"),json.Serialize(folded?-width:width),utf);}
   catch(Exception ex){Trace.WriteLine(ex);toggle.ToolTip="导航设置未保存："+ex.Message;}
  };
  apply();
  w.SizeChanged+=(s,e)=>apply();
  toggle.Click+=(s,e)=>{if(narrow()){RestoreLayout();apply();return;}folded=!folded;apply();save();};
  grip.MouseDoubleClick+=(s,e)=>{width=194;folded=false;apply();save();e.Handled=true;};
  double offset=0;
  grip.DragStarted+=(s,e)=>offset=System.Windows.Input.Mouse.GetPosition(panel).X-col.ActualWidth;
  grip.DragDelta+=(s,e)=>{
   int x=(int)Math.Round(System.Windows.Input.Mouse.GetPosition(panel).X-offset);
   bool compact=x<112;
   if(!compact)width=Math.Min(limit(),Math.Max(168,x));
   if(compact!=folded){folded=compact;apply();}else resize();
  };
  grip.DragCompleted+=(s,e)=>save();
 }
 T UI<T>(string name) where T:FrameworkElement{return (T)w.FindName(name);}
 TextBlock Text(string name){return UI<TextBlock>(name);}
 Button Btn(string name){return UI<Button>(name);}
 static Brush Ink(string s){return (Brush)new BrushConverter().ConvertFromString(s);}
 void Message(string s,bool error=false){Text("Feedback").Text=s;Text("Feedback").Foreground=Ink(error?"#A53227":"#475E74");}
 void Report(string s){w.Dispatcher.Invoke(new Action(()=>Message(s)));}
 string[] Selected(){return checks.Where(x=>x.Value.IsChecked==true).Select(x=>x.Key).ToArray();}
 bool selectingTools;
 void Update(){
  RefreshEstimate();DrawBudget();SyncScenes();
  Text("Count").Text=String.Format("已选 {0} / {1} 项   ·   自动保存",Selected().Length,checks.Count);
 }
 void Hint(){Update();if(!busy)Message(Warning());}
 void Select(IEnumerable<string> keys){
  selectingTools=true;
  try{foreach(var x in checks)x.Value.IsChecked=keys.Contains(x.Key);}
  finally{selectingTools=false;}
  Hint();
 }
 void StoreTools(string[] keys){
   if(File.ReadAllText(config)!=original||File.ReadAllText(catalogPath)!=source)
    throw new IOException("配置已被其他程序修改，请重新打开管理器。");
   if(new HashSet<string>(active.Keys).SetEquals(keys))return;
   // Preserve custom entries that were previously present only in mcp.json.
   var available=json.Deserialize<Map>(source);
   var servers=(Map)available["mcpServers"];
   bool added=false;
   foreach(var pair in active)if(!servers.ContainsKey(pair.Key)){
    servers.Add(pair.Key,pair.Value);added=true;
   }
   if(added){
    string updated=json.Serialize(available);
    ReplaceConfig(catalogPath,updated,null);source=updated;
   }
   var nextDoc=new Map(doc);
   var nextActive=keys.ToDictionary(k=>k,k=>catalog[k]);
   nextDoc["mcpServers"]=nextActive;
   string next=json.Serialize(nextDoc);
   ReplaceConfig(config,next,config+".bak");
   original=next;doc=nextDoc;active=nextActive;
 }
 void SaveTools(){
  if(selectingTools||loading||busy)return;
  var keys=Selected();
  if(new HashSet<string>(active.Keys).SetEquals(keys)){Hint();return;}
  try{
   StoreTools(keys);
  }catch(Exception ex){
   Record("MCP",ex.Message,true);Select(active.Keys);Message("MCP 选择未保存，已还原。"+ex.Message,true);return;
  }
  Update();
  Message(running?"MCP 选择已保存，重启服务后生效。当前服务未中断。":"MCP 选择已自动保存，下次启动服务时生效。");
 }
 void ChooseTools(IEnumerable<string> keys){Select(keys);SaveTools();}
 void AddMcpCard(string k,Map data){
  var cards=UI<UniformGrid>("Cards");

   string name=k,info="自定义 MCP 服务";
   for(int i=0;i<labels.GetLength(0);i++)if(k==labels[i,0]){name=labels[i,1];info=labels[i,2];}
   if(data.ContainsKey("managerPackages")){
    var packages=data["managerPackages"] as Map;
    if(packages!=null&&packages.ContainsKey(k)&&name==k){
     var meta=(Map)packages[k];name=(string)meta["name"];
     info=meta["kind"]+"   ·   "+meta["version"]+"   ·   本地安装";
    }
   }
   var box=new CheckBox{Style=(Style)w.Resources["ToolTile"],IsChecked=active.ContainsKey(k),MinHeight=58};
   var stack=new StackPanel();
   stack.Children.Add(new TextBlock{Text=name,TextTrimming=TextTrimming.CharacterEllipsis,ToolTip=name,FontSize=15,FontWeight=FontWeights.DemiBold,Foreground=Ink("#162F42")});
   stack.Children.Add(new TextBlock{Text=info,FontSize=13,TextWrapping=TextWrapping.Wrap,Margin=new Thickness(0,2,0,0),Foreground=Ink("#53697D")});
   box.Content=stack;AutomationProperties.SetName(box,name);AutomationProperties.SetAutomationId(box,k);
   box.Checked+=(s,e)=>SaveTools();box.Unchecked+=(s,e)=>SaveTools();checks[k]=box;cards.Children.Add(box);
  }
 public Picker(string basePath){
  root=Path.GetFullPath(basePath);
  configRoot=File.Exists(Absolute(@"config\mcp.json"))?Absolute("config"):root;
  config=SettingFile("mcp.json");catalogPath=SettingFile(@"mcp\available.json");exe=EnginePath;
  if(!File.Exists(config)||!File.Exists(catalogPath))throw new Exception("未找到 Qwen 配置。请核对 Qwen.path 中的目录。");
  original=File.ReadAllText(config);source=File.ReadAllText(catalogPath);
  doc=json.Deserialize<Map>(original);active=(Map)doc["mcpServers"];catalog=(Map)json.Deserialize<Map>(source)["mcpServers"];
  foreach(var entry in active)catalog[entry.Key]=entry.Value;
  using(var stream=typeof(Picker).Assembly.GetManifestResourceStream("Main.xaml"))w=(Window)XamlReader.Load(stream);
  SetupSidebar();
  var metadata=json.Deserialize<Map>(source);
  foreach(var k in catalog.Keys)AddMcpCard(k,metadata);
  Btn("Basic").Click+=(s,e)=>ChooseTools(new[]{"context7","filesystem","git","memory"});
  Btn("AllTools").Click+=(s,e)=>ChooseTools(checks.Keys);
  Btn("None").Click+=(s,e)=>ChooseTools(new string[0]);

  Btn("Chat").Click+=(s,e)=>Navigate("ChatRoom");
  Setup();
 }
 class Service{public Process Process;public string Arguments;}
 bool Occupied(){return IPGlobalProperties.GetIPGlobalProperties().GetActiveTcpListeners().Any(a=>a.Port==18080);}
 Service Existing(){
  Service found=null;
  using(var query=new ManagementObjectSearcher("SELECT ProcessId, ExecutablePath, CommandLine FROM Win32_Process WHERE Name='llama-server.exe'")){
   foreach(ManagementObject row in query.Get()){
    if(!IsEngine((string)row["ExecutablePath"]))continue;
    var command=((string)row["CommandLine"]??"").Trim();
    int end=command.StartsWith("\"")?command.IndexOf('"',1)+1:command.IndexOf(' ');
    if(end<=0)continue;
    string args=command.Substring(end).Trim();
    if(!(" "+args+" ").Contains(" --port 18080 "))continue;
    if(found!=null || !args.Contains("--host 127.0.0.1") || !args.Contains(SharedConfig?@"--mcp-servers-config config\mcp.json":"--mcp-servers-config mcp.json"))throw new Exception("检测到不同的启动参数或多个实例，已取消操作。");
    var p=Process.GetProcessById(Convert.ToInt32(row["ProcessId"]));
    if(!IsEngine(p.MainModule.FileName))throw new Exception("服务程序路径不匹配。");
    found=new Service{Process=p,Arguments=args};

   }
  }
  if(found==null&&Occupied())throw new Exception("端口 18080 正由其他进程使用，未停止任何程序。");
  return found;
 }
 string Get(string path){
  var r=(HttpWebRequest)WebRequest.Create(url+path);r.Proxy=null;r.Timeout=2500;r.ReadWriteTimeout=2500;r.AllowAutoRedirect=false;
  using(var resp=r.GetResponse())using(var reader=new StreamReader(resp.GetResponseStream()))return reader.ReadToEnd();
 }
 bool Healthy(){try{return (string)json.Deserialize<Map>(Get("health"))["status"]=="ok";}catch{return false;}}
 bool Stop(Process p){
  if(p==null||p.HasExited)return false;
  if(!IsEngine(p.MainModule.FileName))throw new Exception("进程路径已变化。");
  if(RequestShutdown(p)){
   Report("正在等待服务保存缓存并退出…");
   if(p.WaitForExit(30000))return true;
  }
  if(p.HasExited)return false;
  p.Kill();if(!p.WaitForExit(12000))throw new Exception("旧服务未退出。");
  return true;
 }
 void ReplaceConfig(string path,string content,string backup){
  string tmp=path+"."+Guid.NewGuid().ToString("N")+".tmp";
  try{File.WriteAllText(tmp,content,utf);File.Replace(tmp,path,backup);}finally{if(File.Exists(tmp))File.Delete(tmp);}
 }
 HashSet<string> LoadedTools(){
  List<Map> entries;
  try{entries=new JavaScriptSerializer{MaxJsonLength=16777216}.Deserialize<List<Map>>(Get("tools"));}
  catch(WebException ex){
   var response=ex.Response as HttpWebResponse;
   if(active.Count!=0||response==null||response.StatusCode!=HttpStatusCode.Forbidden)throw;
   response.Dispose();return new HashSet<string>();
  }
  return new HashSet<string>(entries.Where(x=>x.ContainsKey("mcp_server")).Select(x=>(string)x["mcp_server"]));
 }
 void Start(string args,string[] keys,Options expected){
  if(Occupied())throw new Exception("端口 18080 被占用。");
  var si=new ProcessStartInfo(exe,args){WorkingDirectory=root,UseShellExecute=false,CreateNoWindow=true};
  // Only this deployment and its child MCP processes inherit these caches.
  string cache=Path.Combine(ModelsRoot,"mcp","cache");
  si.EnvironmentVariables["npm_config_cache"]=Path.Combine(cache,"npm");
  si.EnvironmentVariables["UV_CACHE_DIR"]=Path.Combine(cache,"uv");
  si.EnvironmentVariables["PIP_CACHE_DIR"]=Path.Combine(cache,"pip");
  si.EnvironmentVariables["PLAYWRIGHT_BROWSERS_PATH"]=Path.Combine(cache,"playwright");
  var p=Process.Start(si);
  try{
   for(int i=0;i<150;i++){
    if(p.HasExited)throw new Exception("服务提前退出，退出码 "+p.ExitCode);
    if(Healthy()){
     Verify(expected);
     if(keys.Length>0){
      var loaded=LoadedTools();
      var missing=keys.Except(loaded).ToArray();
      if(missing.Length>0){string note="未载入 "+String.Join("、",missing)+"，请检查依赖或认证。";Record("MCP",note,true);throw new Exception(note);}
      if(!loaded.SetEquals(keys))throw new Exception("实际加载的服务与选择不一致。");
     }
     if(p.HasExited)throw new Exception("新服务已退出。");
     return;
    }
    if(i%5==0)Report("正在加载模型和 MCP，请稍候…  "+i+" 秒");
    Thread.Sleep(1000);
   }
   throw new Exception("等待服务就绪超时。");
  }catch{Stop(p);throw;}
 }
 [System.Runtime.InteropServices.DllImport("user32.dll")]
 static extern bool IsIconic(IntPtr hwnd);
 [System.Runtime.InteropServices.DllImport("user32.dll")]
 static extern bool ShowWindowAsync(IntPtr hwnd,int command);
 [System.Runtime.InteropServices.DllImport("user32.dll")]
 static extern bool SetForegroundWindow(IntPtr hwnd);
 static void ActivateExisting(){
  try{using(var signal=EventWaitHandle.OpenExisting(WakeName)){signal.Set();return;}}
  catch(WaitHandleCannotBeOpenedException){}catch(UnauthorizedAccessException){}
  using(var self=Process.GetCurrentProcess()){
   foreach(var other in Process.GetProcessesByName(self.ProcessName))using(other){
    try{
     if(other.Id==self.Id||other.SessionId!=self.SessionId||other.MainWindowTitle!="本地模型管理器")continue;
     var hwnd=other.MainWindowHandle;
     if(IsIconic(hwnd))ShowWindowAsync(hwnd,9);
     SetForegroundWindow(hwnd);return;
    }catch(InvalidOperationException){}
   }
  }
 }
 [STAThread] static void Main(string[] args){
  if(args.Length>0&&args[0]=="--signal-server"){Environment.ExitCode=SignalServer(args);return;}
  bool first;
  using(var guard=new Mutex(true,@"Local\QwenMcpPicker_18080",out first)){
   bool login=args.Length>0&&args[0]=="--startup";
   if(!first){if(!login)ActivateExisting();return;}
   try{
    var folder=AppDomain.CurrentDomain.BaseDirectory;
    var pointer=Path.Combine(folder,"Qwen.path");
    var root=args.Length>0&&!login?args[0]:File.Exists(pointer)?File.ReadAllText(pointer).Trim():Path.Combine(folder,"deployment");
    var app=new Application();var picker=new Picker(root);app.Run(picker.w);
   }catch(Exception ex){MessageBox.Show(ex.GetBaseException().Message,"本地模型管理器");}
  }
 }
}
