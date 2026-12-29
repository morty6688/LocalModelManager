using System;
using System.IO;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Diagnostics;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Markup;
using System.Windows.Input;
using System.Web.Script.Serialization;
using Map=System.Collections.Generic.Dictionary<string,object>;

partial class Picker {
 DownloadPanel panel;
 async Task<string> MoveDownloads(string destination,TextBlock status,bool withFiles){
  if(await Task.Run(()=>Existing())!=null)throw new Exception("请先停止模型服务，再迁移文件。");
  await PrepareChatMove();
  string script=Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"migrate.py");
  var si=new ProcessStartInfo("python.exe","-I -u \""+script+"\""){
   WorkingDirectory=root,UseShellExecute=false,CreateNoWindow=true,RedirectStandardInput=true,RedirectStandardOutput=true,RedirectStandardError=true
  };
  string old=ModelsRoot;
  var selected=Current();
  var request=new{src=old,dst=destination,folders=FolderHistory(destination),withFiles=withFiles};
  string success=null;
  using(var process=Process.Start(si)){
   var errors=process.StandardError.ReadToEndAsync();
   byte[] bytes=utf.GetBytes(json.Serialize(request)+"\n");
   process.StandardInput.BaseStream.Write(bytes,0,bytes.Length);
   process.StandardInput.Close();
   string line;
   while((line=await process.StandardOutput.ReadLineAsync())!=null){
    var result=json.Deserialize<Map>(line);
    string message=(string)result["text"];
    switch((string)result["kind"]){
     case "progress":status.Text=message;break;
     case "error":throw new Exception(message);
     case "complete":success=message;break;
    }
   }
   var err=await errors;
   if(success==null)throw new Exception("迁移进程异常退出。"+err.Substring(0,Math.Min(180,err.Length)));
  }
  destinations.Clear();LoadDestinations();
  prefsText=File.Exists(prefs)?File.ReadAllText(prefs):null;
  try{LoadProfiles();EndEdit();}catch(Exception ex){Record("预设",ex.Message,true);}
  if(!withFiles)return success;
  Func<string,string> moved=file=>{
   if(file==null||!file.StartsWith(old+"\\",StringComparison.OrdinalIgnoreCase))return file;
   var next=destination+file.Substring(old.Length);
   return File.Exists(next)?next:file;
  };
  RelocateContexts(moved);
  saved.FileName=moved(saved.FileName);saved.AdapterPath=moved(saved.AdapterPath);
  ReloadWeights(Inventory());
  string model=moved(selected.FileName),extra=moved(selected.AdapterPath);
  if(CanSelect(model))weights.SelectedItem=Add(model);
  SyncEdition();
  if(selected.Heretic&&Compatible(model))edition.SelectedIndex=1;
  if(extra!=null)foreach(ComboBoxItem item in edition.Items)if(SamePath.Equals(extra,item.Tag as string))edition.SelectedItem=item;
  Update();
  return success;
 }
 LocalLibrary library;
 EnvironmentView environment;
 UserControl preferences;
 string currentPage="Home";
 static UserControl PageView(string name){
  using(var src=typeof(Picker).Assembly.GetManifestResourceStream(name+".xaml"))
   return (UserControl)XamlReader.Load(src);
 }
 ToolTip activeTip;
 void SetupNavigation(){
  EventManager.RegisterClassHandler(typeof(ToolTip),ToolTip.OpenedEvent,new RoutedEventHandler((s,e)=>activeTip=(ToolTip)s));
  EventManager.RegisterClassHandler(typeof(ToolTip),ToolTip.ClosedEvent,new RoutedEventHandler((s,e)=>{if(activeTip==s)activeTip=null;}));
  foreach(Button link in UI<StackPanel>("Nav").Children){
   string key=link.Name;
   link.Click+=(s,e)=>Navigate(key);
  }
  Navigate("Home");
  w.Closing+=(s,e)=>{
   if(e.Cancel||busy)return;
   if(panel!=null&&panel.Active){e.Cancel=true;Navigate("Downloads");panel.RequestPause();}
  };
 }
 string modelTab="Library";
 UserControl ModelView(string tab){
  var page=PageView(tab);
  var header=(StackPanel)page.FindName("ModelTabs");
  foreach(var key in new[]{"Library","Downloads"}){
   bool selected=key==tab;
   var link=new Button{
    Content=key=="Library"?"本地模型":"模型下载",Padding=new Thickness(14,5,14,5),Margin=new Thickness(0,0,6,0),
    Background=Ink(selected?"#E0F5EF":"#FFFFFF"),Foreground=Ink(selected?"#086B5A":"#425974")
   };
   System.Windows.Automation.AutomationProperties.SetAutomationId(link,key);
   link.Click+=(s,e)=>{if(currentPage!=key)Navigate(key);};
   header.Children.Add(link);
  }
  return page;
 }
 void OpenSources(){
  if(busy)return;
  Navigate("Preferences");
  if(preferences==null)return;
  preferences.Dispatcher.BeginInvoke(new Action(()=>{
   var scroll=(ScrollViewer)preferences.FindName("SettingsScroll");
   var title=(TextBlock)preferences.FindName("SourcesTitle");
   scroll.ScrollToVerticalOffset(scroll.VerticalOffset+title.TranslatePoint(new Point(0,0),scroll).Y-18);
  }),System.Windows.Threading.DispatcherPriority.Loaded);
 }
 void Navigate(string name){
  if(busy)return;
  try{
   if(activeTip!=null)activeTip.IsOpen=false;
   if(name!="Monitor"&&name!="ChatRoom")RestoreLayout();
   if(name=="ModelManager")name=modelTab;
   UserControl page=null;
   switch(name){
    case "ChatRoom":
     if(chatWindow!=null){
      if(chatWindow.WindowState==WindowState.Minimized)chatWindow.WindowState=WindowState.Normal;
      chatWindow.Activate();return;
     }
     page=ChatPage();break;
    case "Tune":page=OpenTuning();break;
    case "BenchPage":page=OpenBenchmark();break;
    case "Logs":page=OpenLogs();break;
    case "Monitor":
     if(performance==null)performance=new Performance(this);
     page=performance.view;break;
    case "Library":
     if(library==null)library=new LocalLibrary(this);
     page=library.Open();break;
    case "Downloads":
     if(panel==null)panel=new DownloadPanel(this);
     page=panel.Open();break;
    case "McpStore":
     if(mcpBrowser==null)mcpBrowser=new McpBrowser(this);
     page=mcpBrowser.Open();break;
    case "Runtime":
     if(environment==null)environment=new EnvironmentView(this);
     page=environment.Open();break;
    case "Preferences":
     if(preferences==null)preferences=CreatePreferences();
     page=preferences;break;
   }
   // Keep controls mounted so editable combo boxes keep their templates and selection.
   var frame=UI<Grid>("Page");
   if(page!=null&&!frame.Children.Contains(page))frame.Children.Add(page);
   foreach(UIElement child in frame.Children)child.Visibility=child==page?Visibility.Visible:Visibility.Collapsed;
   frame.Visibility=page==null?Visibility.Collapsed:Visibility.Visible;
   UI<Grid>("Dashboard").Visibility=page==null?Visibility.Visible:Visibility.Collapsed;
   bool modelPage=name=="Library"||name=="Downloads";
   if(modelPage)modelTab=name;
   currentPage=name;if(name=="Home")RefreshEstimate();
   if(name=="ChatRoom"){chatReleased=false;SyncChat(chatReady);}
   foreach(Button link in UI<StackPanel>("Nav").Children){
    bool active=link.Name==(modelPage?"ModelManager":name);
    link.Background=Ink(active?"#23514F":"Transparent");
    link.Foreground=Ink(active?"#86F3D7":"#C4D4D7");
    link.FontWeight=active?FontWeights.DemiBold:FontWeights.Normal;
   }
  }catch(Exception ex){
   Text("Activity").Text=ex.GetBaseException().Message;
  }
 }
 UserControl CreatePreferences(){
  var view=PageView("Preferences");
  var folderButton=(Button)view.FindName("Folder");
  Action refreshFolder=()=>{
   folderButton.ToolTip=Path.GetDirectoryName(FinalFile(config));
   ((TextBlock)view.FindName("ConfigPath")).Text="配置目录  ·  "+folderButton.ToolTip;
  };
  refreshFolder();
  folderButton.Click+=(s,e)=>{
   try{
    if(!File.Exists(config))throw new IOException("配置目录不可用，请检查磁盘连接。");
    Process.Start("explorer.exe","\""+Path.GetDirectoryName(FinalFile(config))+"\"");
   }catch(Exception ex){((TextBlock)view.FindName("Status")).Text=ex.Message;}
  };
  var path=(TextBox)view.FindName("Destination");
  var status=(TextBlock)view.FindName("Status");
  var reset=(Button)view.FindName("DefaultDir");
  var move=(CheckBox)view.FindName("MoveFiles");
  var progress=(ProgressBar)view.FindName("Transfer");

  var disk=(CheckBox)view.FindName("DiskCache");
  var limit=(TextBox)view.FindName("CacheSize");
  var browse=(Button)view.FindName("BrowseDir");
  var body=(StackPanel)view.FindName("SettingsBody");
  string downloads=WindowsDownloads();
  bool syncing=false,moving=false;
  Action<string> error=text=>{Record("设置",text,true);status.Text=text;status.Foreground=Ink("#A53227");};
  Action<string> savedNotice=text=>{status.Text=text;status.Foreground=Ink("#087765");};
  BindStartup(view,savedNotice,error);
  BindMaintenance(view,savedNotice,error);
  BindDisplay(view,savedNotice,error);
  BindGuard(view,savedNotice,error);
  BindCacheList(view,savedNotice,error);
  Action syncFolder=()=>{
   path.Text=ModelsRoot;path.ToolTip=ModelsRoot;
   reset.IsEnabled=!SamePath.Equals(ModelsRoot,downloads);
   ((TextBlock)view.FindName("CacheLocation")).ToolTip=CacheRoot;
   refreshFolder();
  };
  syncFolder();
  ((TextBlock)view.FindName("DefaultHint")).Text="留空使用 Windows 下载目录  ·  "+downloads;
  BindUpdatePolicies(view,savedNotice,error);
  ShowSources(view,sources);
  Action<SourcePreferences> display=value=>{
   syncing=true;
   try{ShowSources(view,value);}finally{syncing=false;}
  };
  Action saveSources=()=>{
   if(syncing||moving)return;
   var old=sources;
   try{
    SaveSources(view);
    if(panel!=null&&(old.model!=sources.model||old.lora!=sources.lora||old.fallback!=sources.fallback||old.direct!=sources.direct))panel.SourcesChanged();
    savedNotice("下载源已自动保存，下次请求生效。");
   }catch(Exception ex){display(sources);error(ex.Message);}
  };
  foreach(var pair in SourceIds)((ComboBox)view.FindName("Source_"+pair.Key)).SelectionChanged+=(s,e)=>saveSources();
  foreach(var key in new[]{"DirectMs","Fallback"}){
   var flag=(CheckBox)view.FindName(key);
   flag.Checked+=(s,e)=>saveSources();
   flag.Unchecked+=(s,e)=>saveSources();
  }
  ((Button)view.FindName("ResetSources")).Click+=(s,e)=>{display(new SourcePreferences());saveSources();};

  CacheSettings cache;
  try{cache=ReadCache();}catch(Exception ex){cache=new CacheSettings{Enabled=false};error(ex.Message);}
  var totalBox=(TextBox)view.FindName("CacheTotal");
  totalBox.Text=cache.TotalGiB.ToString();
  Action saveTotal=()=>{
   int value;
   try{
    if(!int.TryParse(totalBox.Text,out value)||value<0||value>4096)throw new Exception("全局上限请输入 0 至 4096 的整数。");
    if(value!=cache.TotalGiB){
     var next=new CacheSettings{Enabled=cache.Enabled,LimitGiB=cache.LimitGiB,TotalGiB=value};
     WriteCache(next);cache=next;cacheClock.Reset();savedNotice("全局缓存上限已保存。");
    }
   }catch(Exception ex){error(ex.Message);}
   totalBox.Text=cache.TotalGiB.ToString();
  };
  totalBox.LostKeyboardFocus+=(s,e)=>saveTotal();
  totalBox.KeyDown+=(s,e)=>{if(e.Key==Key.Enter){saveTotal();e.Handled=true;}};
  Action showCache=()=>{
   syncing=true;
   try{disk.IsChecked=cache.Enabled;limit.IsEnabled=cache.Enabled;limit.Text=cache.LimitGiB.ToString();}
   finally{syncing=false;}
  };
  showCache();
  Action saveCache=()=>{
   if(syncing||moving)return;
   int size;
   if(!int.TryParse(limit.Text,out size)||size<1||size>64){
    if(disk.IsChecked==true){error("缓存上限请输入 1 至 64 的整数，已保留原值。");return;}
    size=cache.LimitGiB;
   }
   var next=new CacheSettings{Enabled=disk.IsChecked==true,LimitGiB=size,TotalGiB=cache.TotalGiB};
   if(next.Enabled==cache.Enabled&&next.LimitGiB==cache.LimitGiB)return;
   try{
    WriteCache(next);cache=next;limit.IsEnabled=cache.Enabled;
    savedNotice("磁盘缓存设置已自动保存，下次启动服务时生效。");
   }catch(Exception ex){showCache();error(ex.Message);}
  };
  RoutedEventHandler toggleDisk=(s,e)=>{if(!syncing){saveCache();showCache();}};
  disk.Checked+=toggleDisk;
  disk.Unchecked+=toggleDisk;
  limit.TextChanged+=(s,e)=>saveCache();
  limit.LostKeyboardFocus+=(s,e)=>showCache();
  limit.KeyDown+=(s,e)=>{if(e.Key==Key.Enter||e.Key==Key.Escape){e.Handled=true;showCache();}};

  Action applyDirectory=async()=>{
   if(moving||busy||SamePath.Equals(path.Text,ModelsRoot))return;
   try{
    var target=NormalizeFolder(String.IsNullOrWhiteSpace(path.Text)?downloads:path.Text);
    if(SamePath.Equals(target,ModelsRoot)){syncFolder();return;}
    if(panel!=null&&panel.Active)throw new Exception("请先暂停模型下载或等待查询完成，再更改目录。");
    bool withFiles=move.IsChecked==true;
    string message="下载目录已自动保存。";
    if(SharedConfig||withFiles){
     if(running)throw new Exception("请先停止模型服务，再更改下载目录。");
     moving=true;Lock(true);body.IsEnabled=false;
     progress.Visibility=Visibility.Visible;status.Text="正在检查服务状态…";status.Foreground=Ink("#53697D");
     message=await MoveDownloads(target,status,withFiles);
    }else{SetDestination(target);ReloadWeights(Inventory());}
    if(panel!=null)panel.FolderChanged();
    move.IsChecked=false;syncFolder();savedNotice(message);
   }catch(Exception ex){syncFolder();error(ex.Message);}
   finally{
    if(moving){progress.Visibility=Visibility.Collapsed;body.IsEnabled=true;Lock(false);moving=false;}
   }
  };
  path.TextChanged+=(s,e)=>{
   path.ToolTip=path.Text;reset.IsEnabled=!SamePath.Equals(path.Text,downloads);
   if(!SamePath.Equals(path.Text,ModelsRoot)){status.Text="按 Enter 或移开焦点应用目录，按 Esc 还原。";status.Foreground=Ink("#53697D");}
  };
  path.KeyDown+=(s,e)=>{
   if(e.Key==Key.Enter){e.Handled=true;applyDirectory();}
   else if(e.Key==Key.Escape){e.Handled=true;syncFolder();savedNotice("已保留原下载目录。");}
  };
  path.LostKeyboardFocus+=(s,e)=>{
   if(e.NewFocus!=null&&e.NewFocus!=browse&&e.NewFocus!=reset&&e.NewFocus!=move)applyDirectory();
  };
  move.Click+=(s,e)=>{
   if(!SamePath.Equals(path.Text,ModelsRoot))applyDirectory();
   else{status.Foreground=Ink("#53697D");status.Text=move.IsChecked==true?"下次更改目录时将一并迁移已有文件。":"仅配置和本地数据随目录迁移。";}
  };
  reset.Click+=(s,e)=>{path.Text=downloads;applyDirectory();};
  browse.Click+=(s,e)=>{
   try{
    string selected=FolderPicker.Choose(w,Directory.Exists(path.Text)?path.Text:ModelsRoot);
    if(selected!=null){path.Text=selected;applyDirectory();}
    else path.Focus();
   }catch(Exception ex){error(ex.Message);}
  };
  w.Closing+=(s,e)=>{
   if(!e.Cancel&&!busy&&view.IsVisible&&!SamePath.Equals(path.Text,ModelsRoot)){
    applyDirectory();if(moving)e.Cancel=true;
   }
  };

  return view;
 }
 class Variant {
  public string name{get;set;}
  public string version{get;set;}
  public long size{get;set;}
  public int parts{get;set;}
  public string state{get;set;}
  public long Bytes{get{return size;}}
  public string Guide{get{
   var m=System.Text.RegularExpressions.Regex.Match(Label,@"(?:^|[-_.])(?:(UD)-)?(?:I?Q([1-8])(?:_[A-Z0-9]+)*|([B]?F16|F32))$",System.Text.RegularExpressions.RegexOptions.IgnoreCase);
   if(!m.Success)return "查看模型卡";
   if(m.Groups[3].Success)return m.Groups[3].Value.ToUpperInvariant()+" · 浮点";
   int bits=int.Parse(m.Groups[2].Value);
   return bits+" 位 · "+(bits<=2?"极限压缩":bits==3?"节省空间":bits==4?"均衡":"精度优先");
  }}
  public string Label{get{return Path.GetFileNameWithoutExtension(name);}}
  public string SizeText{get{return Format(size);}}
 }
 static string Format(long value){return value>=1073741824?String.Format("{0:0.00} GiB",value/1073741824.0):String.Format("{0:0.0} MiB",value/1048576.0);}
 class DownloadPanel {
  UserControl window;
  Picker main;
  ComboBox repo;
  TextBox filter;
  string resolved;
  DataGrid list;
  ProgressBar bar;
  Process worker;
  bool cancel,loading;
  string action,repoId,folder,lastFile,previousName,previousRepo;
  JavaScriptSerializer codec=new JavaScriptSerializer{MaxJsonLength=16*1024*1024};
  List<Variant> options=new List<Variant>();
  T Elem<T>(string key) where T:FrameworkElement{return (T)window.FindName(key);}
  Button ButtonFor(string key){return Elem<Button>(key);}
  TextBlock Txt(string key){return Elem<TextBlock>(key);}
  public bool Active{get{return worker!=null;}}
  bool IsLora{get{return Elem<ComboBox>("Category").SelectedIndex==1;}}
  string Src{get{return IsLora?main.sources.lora:main.sources.model;}}
  void Info(string text,bool error=false){
   if(error)main.Record("模型下载",text,true);
   Txt("Status").Text=text;Txt("Status").Foreground=Ink(error?"#A53227":"#435D74");
  }
  void Inputs(){
   Elem<StackPanel>("Inputs").IsEnabled=filter.IsEnabled=list.IsEnabled=!Active;
   var v=list.SelectedItem as Variant;
   ButtonFor("GetModel").IsEnabled=!Active&&v!=null;
   ButtonFor("GetModel").Content=v!=null&&v.state=="本地已有"?"校验本地文件":v!=null&&v.state=="可续传"?"继续下载":"下载所选版本";
   ButtonFor("Pause").IsEnabled=Active&&!cancel;
   ButtonFor("Pause").Content=action=="download"?"暂停":"取消";
   main.Text("Activity").Text=Active?(action=="download"?"模型下载中…":"正在查询模型…"):"";

  }
  void Filter(){
   var card=ButtonFor("ModelCard");
   card.Visibility=repoId==null?Visibility.Collapsed:Visibility.Visible;
   card.ToolTip="在浏览器查看"+(resolved=="ms"?"魔搭":"Hugging Face")+"发布者提供的模型介绍和使用说明";
   list.Columns[1].Visibility=IsLora?Visibility.Collapsed:Visibility.Visible;
   string key=filter.Text.Trim();
   var rows=options.Where(v=>v.name.IndexOf(key,StringComparison.OrdinalIgnoreCase)>=0).ToList();
   list.ItemsSource=rows;if(rows.Count==1)list.SelectedIndex=0;
   Txt("Empty").Visibility=rows.Count==0?Visibility.Visible:Visibility.Collapsed;
   Txt("Empty").Text=options.Count==0?"选择仓库后，点击「查看版本」":"未找到匹配的版本";
   Txt("Versions").Text=(IsLora?"LoRA 适配器":"GGUF 版本")+"   ·   "+rows.Count;
   Inputs();
  }
  public void Invalidate(){if(!Active){Clear();Info("本地模型已更新，请重新查看版本。");}}
  void Clear(){
   if(loading||Active)return;
   options.Clear();repoId=null;resolved=null;Route();Filter();
   bar.Value=0;Txt("Amount").Text="";
   Info(IsLora?"仅支持 GGUF LoRA。请核对基础模型，不能直接加载 safetensors。":"只列出有 SHA-256 的完整主模型。分片会自动合并显示。");
  }
  string inputRepo;
  NetworkInterface Adapter(){
   return NetworkInterface.GetAllNetworkInterfaces().Where(n=>n.OperationalStatus==OperationalStatus.Up&&
    (n.NetworkInterfaceType==NetworkInterfaceType.Wireless80211||n.NetworkInterfaceType==NetworkInterfaceType.Ethernet)
    &&n.GetIPProperties().GatewayAddresses.Any(x=>x.Address.AddressFamily==AddressFamily.InterNetwork)
    &&!System.Text.RegularExpressions.Regex.IsMatch(n.Name+" "+n.Description,"tun|virtual|vpn|tap-|meta|wireguard",System.Text.RegularExpressions.RegexOptions.IgnoreCase))
    .OrderByDescending(n=>n.NetworkInterfaceType==NetworkInterfaceType.Wireless80211).FirstOrDefault();
  }
  void Route(){
   string src=resolved??Src;
   var nic=src=="ms"&&main.sources.direct?Adapter():null;
   Txt("Route").Text=(resolved==null?"首选  ":"当前  ")+(src=="ms"?"魔搭 ModelScope":"Hugging Face")+
    (src!=Src?"  ·  已切换备用源":"")+(nic==null?"":"  ·  "+nic.Name+" 直连");
  }
  void ShowFolder(){
   Txt("Space").Text="可用空间  "+main.FreeSpace;
  }
  bool refreshSources;
  public void SourcesChanged(){
   if(Active){refreshSources=true;return;}
   Clear();
  }
  public void FolderChanged(){
   folder=main.ModelsRoot;ShowFolder();Clear();
   Info("下载设置已更新，请重新查看版本。");
  }
  public DownloadPanel(Picker picker){
   main=picker;folder=main.ModelsRoot;lastFile=main.SettingFile("download-selection.json");
   window=main.ModelView("Downloads");
   repo=Elem<ComboBox>("Repo");filter=Elem<TextBox>("Filter");
   bar=Elem<ProgressBar>("Bar");list=Elem<DataGrid>("Files");
   ButtonFor("ModelCard").Click+=(s,e)=>{
    if(String.IsNullOrEmpty(repoId))return;
    var site=resolved=="ms"?"https://modelscope.cn/models/":"https://huggingface.co/";
    try{Process.Start(new ProcessStartInfo(site+repoId){UseShellExecute=true});}
    catch(Exception ex){Info(ex.Message,true);}
   };
   repo.Text="unsloth/Qwen4-35B-A3B-GGUF";
   try{
    var last=codec.Deserialize<Map>(File.ReadAllText(lastFile));
    Elem<ComboBox>("Category").SelectedIndex=last.ContainsKey("lora")&&(bool)last["lora"]?1:0;repo.Text=(string)last["repo"];
    previousName=(string)last["name"];previousRepo=repo.Text;
   }catch{}
   ShowFolder();
   inputRepo=repo.Text;
   repo.AddHandler(TextBoxBase.TextChangedEvent,new TextChangedEventHandler((s,e)=>{
    if(inputRepo==repo.Text)return;
    inputRepo=repo.Text;
    if(!loading){filter.Clear();Clear();}
   }));
   repo.KeyDown+=(s,e)=>{if(e.Key==Key.Enter&&!repo.IsDropDownOpen)Run(repo.Text.Contains("/")?"list":"search");};
   Elem<ComboBox>("Category").SelectionChanged+=(s,e)=>{
    string example="OS-Software/Qwen4-35B-A3B-Uncensored-Heretic-v3-GGUF";
    if(IsLora){if(repo.Text=="unsloth/Qwen4-35B-A3B-GGUF")repo.Text=example;}
    else if(repo.Text==example){repo.Text="unsloth/Qwen4-35B-A3B-GGUF";}
    filter.Clear();Clear();
   };
   ButtonFor("SourceSettings").Click+=(s,e)=>main.OpenSources();
   filter.TextChanged+=(s,e)=>Filter();
   list.SelectionChanged+=(s,e)=>Inputs();
   list.LoadingRow+=(s,e)=>{var v=e.Row.Item as Variant;e.Row.ToolTip=IsLora&&v!=null?v.name:null;};
   ButtonFor("Search").Click+=(s,e)=>Run("search");
   ButtonFor("Lookup").Click+=(s,e)=>Run("list");
   ButtonFor("GetModel").Click+=(s,e)=>Run("download");
   ButtonFor("Pause").Click+=(s,e)=>RequestPause();
   ButtonFor("OpenFolder").Click+=(s,e)=>{
    try{Directory.CreateDirectory(folder);Process.Start("explorer.exe","\""+folder+"\"");}catch(Exception ex){Info(ex.Message,true);}
   };
   Route();Clear();
  }
  public UserControl Open(){if(!Active)ShowFolder();return window;}
  public void RequestPause(){
   if(!Active||cancel)return;
   cancel=true;Inputs();Info("正在暂停，保留已写入的数据。等待完成后可关闭管理器。");
   try{worker.StandardInput.WriteLine("pause");worker.StandardInput.Flush();}catch{}
  }
  void Handle(Map data){
   string kind=(string)data["kind"];
   if(kind=="error")throw new Exception((string)data["text"]);
   if(kind=="paused"){Info("已暂停，选择同一版本可继续。");return;}
   if(kind=="source"){resolved=(string)data["src"];Route();return;}
   if(kind=="repos"){
    resolved=(string)data["src"];Route();
    var names=codec.ConvertToType<List<string>>(data["items"]);
    if(names.Count==0)throw new Exception("没有搜索到公开 GGUF 仓库，请更换关键词。");
    loading=true;repo.ItemsSource=names;repo.SelectedIndex=0;loading=false;
    repoId=null;filter.Clear();options.Clear();Filter();
    Info("找到 "+names.Count+" 个仓库，选择后点击「查看版本」。");
    window.Dispatcher.BeginInvoke(new Action(()=>{if(window.IsVisible)repo.IsDropDownOpen=true;}));
   }else if(kind=="list"){
    resolved=(string)data["src"];Route();repoId=(string)data["repo"];
    options=codec.ConvertToType<List<Variant>>(data["items"]);
    Txt("Space").Text="可用空间  "+Format(Convert.ToInt64(data["free"]));
    Filter();
    if(repoId==previousRepo){var prev=options.FirstOrDefault(x=>x.name==previousName);if(prev!=null&&list.Items.Contains(prev)){list.SelectedItem=prev;list.ScrollIntoView(prev);}}
    Info(options.Count>0?"选择一个版本下载。已下载的分片会自动复用。":"未找到完整且可校验的 GGUF 主模型。",options.Count==0);
   }else if(kind=="progress"){
    long done=Convert.ToInt64(data["done"]),total=Convert.ToInt64(data["total"]);
    bar.IsIndeterminate=false;bar.Value=100.0*done/total;
    Txt("Amount").Text=Format(done)+" / "+Format(total)+"   "+bar.Value.ToString("0.0")+"%";
    main.Text("Activity").Text="模型下载  "+bar.Value.ToString("0.0")+"%";
    if(!cancel)Info((string)data["text"]);
   }else if(kind=="complete"){
    string path=(string)data["path"];main.Record("模型下载","校验通过 "+Path.GetFileName(path));
    if(IsLora)main.SyncEdition();else main.Add(path);bar.IsIndeterminate=false;bar.Value=100;Txt("Amount").Text="100%";
    Info(IsLora?"LoRA 校验通过，可在启动台的版本列表中选择。":"SHA-256 校验通过，已加入模型列表。当前服务未改变。");
    main.Message(IsLora?"LoRA 已就绪，请在版本列表中选择。":"模型已就绪，可从下拉列表选择 "+Short(path));
    var v=list.SelectedItem as Variant;
    if(v!=null){v.state="本地已有";list.Items.Refresh();}
    ShowFolder();
   }
  }
  async void Run(string op){
   if(Active)return;
   string value=repo.Text.Trim();
   if(value.Length==0){Info("请输入模型关键词或仓库地址。",true);return;}
   action=op;cancel=false;
   var selected=list.SelectedItem as Variant;
   var request=new Map{{"folder",folder},{"lora",IsLora},{"action",op},{"src",op=="download"?resolved:Src},{"fallback",main.sources.fallback},{"repo",op=="download"?repoId:value}};
   if(op=="download"){
    if(selected==null||repoId==null)return;
    request["name"]=selected.name;request["size"]=selected.size;request["version"]=selected.version;
   }
   try{
    if(main.sources.direct&&(Src=="ms"||main.sources.fallback)&&Adapter()!=null){
     var n=Adapter();if(n==null)throw new Exception("物理网卡不可用，请改用默认网络。");
     request["index"]=n.GetIPProperties().GetIPv4Properties().Index;
     request["ip"]=n.GetIPProperties().UnicastAddresses.First(a=>a.Address.AddressFamily==AddressFamily.InterNetwork).Address.ToString();
    }
    if(op=="download"){previousRepo=repoId;previousName=selected.name;File.WriteAllText(lastFile,codec.Serialize(new{lora=IsLora,repo=repoId,name=selected.name}),utf);}
    var script=Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"download.py");
    var si=new ProcessStartInfo("python.exe","-I -u \""+script+"\""){WorkingDirectory=main.root,UseShellExecute=false,CreateNoWindow=true,RedirectStandardInput=true,RedirectStandardOutput=true,RedirectStandardError=true};
    worker=Process.Start(si);Inputs();bar.Value=0;bar.IsIndeterminate=true;Txt("Amount").Text="";
    Info(op=="download"?"正在核对下载信息…":op=="search"?"正在搜索模型仓库…":"正在读取仓库文件…");
    var err=worker.StandardError.ReadToEndAsync();
    byte[] b=utf.GetBytes(codec.Serialize(request)+"\n");worker.StandardInput.BaseStream.Write(b,0,b.Length);worker.StandardInput.BaseStream.Flush();
    string line;bool finished=false;
    while((line=await worker.StandardOutput.ReadLineAsync())!=null){
     var data=codec.Deserialize<Map>(line);
     Handle(data);finished=(string)data["kind"]!="progress"&&(string)data["kind"]!="source";
    }
    string failure=await err;
    if(!finished)throw new Exception("下载进程异常结束。"+failure.Substring(0,Math.Min(failure.Length,180)));
   }catch(Exception ex){Info("未完成："+ex.Message,true);}
   finally{
    loading=false;bar.IsIndeterminate=false;
    if(worker!=null){worker.Dispose();worker=null;}
    if(op=="download"&&selected!=null&&selected.state!="本地已有"){selected.state="可续传";list.Items.Refresh();}
    if(refreshSources){refreshSources=false;Clear();}
    Inputs();
    if(main.currentPage=="Library"&&main.library!=null)main.library.DownloadFinished();
   }
  }
 }
}




