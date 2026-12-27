using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Web.Script.Serialization;
using Map=System.Collections.Generic.Dictionary<string,object>;

partial class Picker {
 McpBrowser mcpBrowser;
 class Package {
  public string name{get;set;}
  public string version{get;set;}
  public string key{get;set;}
  public string kind{get;set;}
  public string publisher{get;set;}
  public string description{get;set;}
  public string requires{get;set;}
  public string state{get;set;}
  public string subtitle{get{return (kind=="npm"?"npm":"PyPI")+"   ·   "+version;}}
 }
 void RegisterPackage(Package item,Map configEntry){
  if(File.ReadAllText(catalogPath)!=source||catalog.ContainsKey(item.key))throw new Exception("工具目录已变化，请重新打开管理器。");
  var data=json.Deserialize<Map>(source);
  ((Map)data["mcpServers"]).Add(item.key,configEntry);
  if(!data.ContainsKey("managerPackages"))data["managerPackages"]=new Map();
  ((Map)data["managerPackages"])[item.key]=new Map{{"name",item.name},{"version",item.version},{"kind",item.kind}};
  string next=json.Serialize(data);
  var tmp=catalogPath+"."+Guid.NewGuid().ToString("N")+".tmp";
  try{
   File.WriteAllText(tmp,next,utf);
   File.Replace(tmp,catalogPath,null);
  }finally{if(File.Exists(tmp))File.Delete(tmp);}
  source=next;catalog.Add(item.key,configEntry);
  AddMcpCard(item.key,data);
  Hint();
 }
 class LocalMcp {
  public string key{get;set;}
  public string name{get;set;}
  public string title{get;set;}
  public string kind{get;set;}
  public string version{get;set;}
  public string latest{get;set;}
  public string status{get;set;}
  public string scope{get;set;}
  public string failure{get;set;}
  public bool enabled{get;set;}
  public bool update{get;set;}
 }
 static string Fingerprint(string s){
  using(var hash=System.Security.Cryptography.SHA256.Create())
   return BitConverter.ToString(hash.ComputeHash(utf.GetBytes(s))).Replace("-","").ToLowerInvariant();
 }
 void RefreshMcpCatalog(){
  original=File.ReadAllText(config);source=File.ReadAllText(catalogPath);
  doc=json.Deserialize<Map>(original);active=(Map)doc["mcpServers"];
  var data=json.Deserialize<Map>(source);catalog=(Map)data["mcpServers"];
  foreach(var item in active)catalog[item.Key]=item.Value;
  UI<System.Windows.Controls.Primitives.UniformGrid>("Cards").Children.Clear();checks.Clear();
  foreach(var key in catalog.Keys)AddMcpCard(key,data);
  Hint();
 }
 class McpBrowser {
  readonly Picker host;
  readonly UserControl view=PageView("McpStore");
  readonly JavaScriptSerializer codec=new JavaScriptSerializer();
  readonly ListBox results;
  readonly TextBox query;
  string registry,defaultRegistry;
  bool working;
  T Get<T>(string name) where T:FrameworkElement{return (T)view.FindName(name);}
  TextBlock Txt(string key){return Get<TextBlock>(key);}
  Button Install{get{return Get<Button>("InstallMcp");}}
  Package Current{get{return results.SelectedItem as Package;}}
  public UserControl Open(){
   if(defaultRegistry!=host.sources.registry){
    defaultRegistry=registry=host.sources.registry;
    if(!working&&results.Items.Count>0)Clear();
   }
   Get<Button>("McpSourceSettings").Content=defaultRegistry=="registry"?"MCP Registry":defaultRegistry=="npm"?"npm":"PyPI 精确包名";
   Txt("Placeholder").Text=defaultRegistry=="pypi"?"完整包名，如 mcp-server-time":"输入关键词或包名，如 playwright";
   Txt("Location").Text="共享目录   ·   "+host.ModelsRoot;
   if(managing&&host.currentPage!="McpStore")Manage("updates",automatic:true);
   return view;
  }
  public McpBrowser(Picker main){
   host=main;results=Get<ListBox>("Packages");query=Get<TextBox>("Keywords");
   query.TextChanged+=(s,e)=>Txt("Placeholder").Visibility=query.Text.Length>0?Visibility.Collapsed:Visibility.Visible;
   query.KeyDown+=(s,e)=>{if(e.Key==Key.Enter){e.Handled=true;Run(false);}};
   Get<Button>("McpSourceSettings").Click+=(s,e)=>host.OpenSources();
   foreach(var word in new[]{"Playwright","GitHub","SQLite","Notion","Fetch","Time"}){
    var tag=new Button{Content=word,Padding=new Thickness(9,4,9,4),Margin=new Thickness(6,0,0,0),FontSize=13};
    tag.Click+=(s,e)=>{
     string term=word.ToLowerInvariant();
     query.Text=word=="Time"||word=="Fetch"?"pypi:mcp-server-"+term:defaultRegistry=="pypi"?"registry:"+term:term;
     Run(false);
    };
    Get<StackPanel>("Quick").Children.Add(tag);
   }
   Get<Button>("GoHome").Click+=(s,e)=>host.Navigate("Home");
   Get<Button>("FindMcp").Click+=(s,e)=>Run(false);
   results.SelectionChanged+=(s,e)=>Detail();
   BindManagement();
   Install.Click+=(s,e)=>Run(true);
  }
  void Clear(){
   results.ItemsSource=null;Txt("Hits").Text="";Txt("Empty").Text="输入关键词或选择常用搜索";
   Txt("Empty").Visibility=Visibility.Visible;Detail();
  }
  void Info(string s,bool error=false){if(error||s.StartsWith("已安装 ")||s.StartsWith("已更新 ")||s.StartsWith("已卸载 ")||s.StartsWith("更新完成")||s.StartsWith("检查完成"))host.Record("MCP",s,error);Txt("Status").Text=s;Txt("Status").Foreground=Ink(error?"#A53227":"#475E74");}
  void Detail(){
   var item=Current;
   Txt("PackageName").Text=item==null?"安装说明":item.name;
   Txt("PackageInfo").Text=item==null?"":item.subtitle+"   ·   stdio";
   Txt("Publisher").Text=item==null?"":(registry=="registry"?"登记名称   ":"发布信息   ")+item.publisher;
   Txt("Summary").Text=item==null?"官方目录列出 npm 和 PyPI 的本地服务。也可以切换到 npm 搜索，或输入完整的 PyPI 包名。":item.description;
   Txt("Needs").Text=item==null?"":item.requires!=""?"启用前需手动配置 "+item.requires:
    registry!="registry"?"请核对该包支持 stdio 并确认所需参数及密钥。":"请确认包来源可信，启用后将以本机用户权限运行。";
   Install.Content=item!=null&&item.state=="已安装"?"已安装":"下载并安装";
   Install.IsEnabled=!working&&item!=null&&item.state!="已安装";
  }
  bool Installed(Package item){
   if(host.catalog.ContainsKey(item.key))return true;
   if(item.name=="@modelcontextprotocol/server-filesystem"&&host.catalog.ContainsKey("filesystem"))return true;
   if(item.kind=="npm")return host.catalog.Values.OfType<Map>().Any(entry=>entry.ContainsKey("args")&&
    (entry["args"] as System.Collections.IEnumerable??new object[0]).Cast<object>().Any(a=>
     (a as string??"").Replace('\\','/').IndexOf("node_modules/"+item.name+"/",StringComparison.OrdinalIgnoreCase)>=0));
   return (item.name=="mcp-server-git"&&host.catalog.ContainsKey("git"))||
    (item.name=="markitdown-mcp"&&host.catalog.ContainsKey("markitdown"))||
    (item.name=="serena-agent"&&host.catalog.ContainsKey("serena"));
  }
  bool managing=true;
  LocalMcp pending;
  bool removing,batchPending;
  string progressPrefix="";
  List<LocalMcp> installed=new List<LocalMcp>();
  List<Package> suggested;
  readonly List<Package> selectedTools=new List<Package>();
  readonly Dictionary<string,string> installErrors=new Dictionary<string,string>();
  void UpdateSelection(){
   var button=Get<Button>("InstallSelected");
   button.IsEnabled=selectedTools.Count>0;
   button.Content="安装所选（"+selectedTools.Count+"）";
  }
  bool recommending;
  void Recommendations(bool show){
   if(working||host.busy)return;
   Dismiss();recommending=show;
   if(!show){selectedTools.Clear();installErrors.Clear();}
   Get<Border>("InventoryCard").Visibility=Get<StackPanel>("InventoryTools").Visibility=show?Visibility.Collapsed:Visibility.Visible;
   Get<Border>("RecommendationCard").Visibility=show?Visibility.Visible:Visibility.Collapsed;
   Get<Button>("Recommend").Content=show?"返回已安装":"推荐安装";
   DrawRows();
   if(show)Info("按需安装即可。安装后到启动台勾选，启用后工具会以你的 Windows 用户权限运行。");
   else Info("检查更新不会自动安装新版本。");
  }
  void DrawRecommendations(){
   var list=Get<StackPanel>("Recommendations");list.Children.Clear();
   AddSuggestion("Fetch","网页阅读","给出公开网址，让模型读取正文。仅用于可信链接。","pypi","mcp-server-fetch");
   AddSuggestion("Time","时间换算","查询当前时间、换算时区，适合跨国会议和行程安排。","pypi","mcp-server-time");
   AddSuggestion("MarkItDown","文档整理","把本地 Office 文件或 PDF 转成文本，供模型总结。只提供可信文件。","pypi","markitdown-mcp");
   AddSuggestion("Context7","编程查文档","查询库和框架的用法。查询内容会发送给 Context7，请勿包含密钥。","npm","@upstash/context7-mcp");
   AddSuggestion("Playwright","网页测试","让模型操作浏览器、填写表单或截图。建议使用独立测试账号。","npm","@playwright/mcp");
   AddSuggestion("Memory","长期记忆","把常用偏好和项目关系保存在本地，便于跨对话复用。不要写入密码。","npm","@modelcontextprotocol/server-memory");
   AddSuggestion("Sequential Thinking","复杂规划","把多步骤任务拆开并逐步修订。简单问答通常用不上。","npm","@modelcontextprotocol/server-sequential-thinking");
   UpdateSelection();
  }
  void AddSuggestion(string title,string use,string detail,string kind,string name){
   bool exists=installed.Any(x=>x.kind==kind&&x.name==name);
   var item=new Package{name=name,kind=kind};
   if(exists){selectedTools.RemoveAll(x=>x.name==name);installErrors.Remove(name);}
   var row=new DockPanel{Margin=new Thickness(0,10,4,10)};
   var check=new CheckBox{IsEnabled=!exists,IsChecked=selectedTools.Any(x=>x.name==name),
    VerticalAlignment=VerticalAlignment.Center,Margin=new Thickness(0,0,12,0)};
   System.Windows.Automation.AutomationProperties.SetAutomationId(check,"Pick_"+title.Replace(" ",""));
   System.Windows.Automation.AutomationProperties.SetName(check,"选择 "+title);
   RoutedEventHandler changed=(s,e)=>{
    Dismiss();
    selectedTools.RemoveAll(x=>x.name==name);
    if(check.IsChecked==true)selectedTools.Add(item);
    UpdateSelection();
   };
   check.Checked+=changed;check.Unchecked+=changed;
   DockPanel.SetDock(check,Dock.Left);row.Children.Add(check);
   var button=new Button{Content=exists?"已安装":"安装",IsEnabled=!exists,Padding=new Thickness(14,6,14,6),
    VerticalAlignment=VerticalAlignment.Center,Foreground=Ink(exists?"#53697D":"#087765"),MinWidth=84,Margin=new Thickness(14,0,0,0)};
   System.Windows.Automation.AutomationProperties.SetAutomationId(button,"Suggest_"+title.Replace(" ",""));
   button.Click+=(s,e)=>Manage("resolve",null,new List<Package>{item});
   DockPanel.SetDock(button,Dock.Right);row.Children.Add(button);
   var label=new StackPanel();
   label.Children.Add(new TextBlock{Text=use+"   ·   "+title,FontWeight=FontWeights.DemiBold,FontSize=15});
   label.Children.Add(new TextBlock{Text=detail,TextWrapping=TextWrapping.Wrap,Margin=new Thickness(0,3,0,3),Foreground=Ink("#425974")});
   label.Children.Add(new TextBlock{Text=(kind=="npm"?"npm":"PyPI")+"   ·   "+name,FontSize=12,Foreground=Ink("#627789"),TextWrapping=TextWrapping.Wrap});
   if(installErrors.ContainsKey(name))label.Children.Add(new TextBlock{Text=installErrors[name],TextWrapping=TextWrapping.Wrap,Foreground=Ink("#AC3527"),FontSize=12});
   row.Children.Add(label);
   Get<StackPanel>("Recommendations").Children.Add(new Border{Child=row,BorderBrush=Ink("#E6EDF0"),BorderThickness=new Thickness(0,1,0,0)});
  }
  async Task PreviewSuggestions(List<Package> items){
   var ready=new List<Package>();
   foreach(var item in items){
    installErrors.Remove(item.name);
    Info("正在查询 "+item.name+" 的最新版本…");
    try{
     var data=await Worker(new {action="resolve",item=item,sources=host.sources});
     var pkg=codec.ConvertToType<Package>(data["item"]);
     if(pkg.name!=item.name||pkg.kind!=item.kind||Installed(pkg))throw new IOException("包信息不匹配或已经安装。请刷新列表。");
     ready.Add(pkg);
    }catch(Exception ex){host.Record("MCP",item.name+" · "+ex.GetBaseException().Message,true);installErrors[item.name]="查询失败："+ex.GetBaseException().Message;}
   }
   DrawRecommendations();
   int failed=items.Count-ready.Count;
   if(failed>0)Info(failed+" 项查询失败，请查看对应条目。只有下方列出的工具会安装。",true);
   else Info("仅安装你信任的工具。");
   if(ready.Count==0)return;
   suggested=ready;
   Txt("ConfirmText").Text="将安装 "+ready.Count+" 项，安装后默认不启用。\n"+
    String.Join("\n",ready.Select(x=>x.name+"   ·   "+x.subtitle));
   var ok=Get<Button>("ApplyMcp");ok.Content="确认安装";ok.Background=Ink("#087765");
   Get<Border>("ConfirmBox").Visibility=Visibility.Visible;
  }
  async Task InstallSuggestions(List<Package> items){
   int failed=0;
   for(int i=0;i<items.Count;i++){
    var item=items[i];
    progressPrefix="["+(i+1)+" / "+items.Count+"]  ";
    try{
     await InstallPackage(item);
     selectedTools.RemoveAll(x=>x.name==item.name);
     installErrors.Remove(item.name);
    }catch(Exception ex){
     failed++;
     host.Record("MCP",item.name+" · "+ex.GetBaseException().Message,true);installErrors[item.name]="安装失败："+ex.GetBaseException().Message;
    }finally{progressPrefix="";}
   }
   Info("安装成功 "+(items.Count-failed)+" 项。"+(installErrors.Count>0?"未完成项可查看原因后重试。":"")+
    (items.Count>failed?"新工具尚未启用，请到启动台勾选，下次启动服务时生效。":""),installErrors.Count>0);
  }
  async Task InstallPackage(Package item){
   if(Installed(item)||File.ReadAllText(host.catalogPath)!=host.source)throw new IOException("工具已安装或目录已变化，请重新打开管理器。");
   Info(progressPrefix+"准备安装 "+item.name+"…");
   var data=await Worker(new {action="install",item=item,folder=host.ModelsRoot,sources=host.sources});
   host.RegisterPackage(item,(Map)data["config"]);
   item.state="已安装";
   installed.RemoveAll(row=>row.key==item.key);
   installed.Add(new LocalMcp{key=item.key,kind=item.kind,name=item.name,title=item.name,version=item.version,status="未检查",scope="卸载将移除登记和独立安装目录。"});
   Info("已安装 "+item.name+"，尚未启用。请到启动台勾选，下次启动服务时生效。");
  }


  void BindManagement(){
   Get<Button>("InstallSelected").Click+=(s,e)=>Manage("resolve",null,selectedTools.ToList());
   Get<Button>("Recommend").Click+=(s,e)=>Recommendations(!recommending);
   Get<Button>("ShowInstalled").Click+=(s,e)=>{if(recommending)Recommendations(false);SwitchMode(true);};
   Get<Button>("ShowSearch").Click+=(s,e)=>SwitchMode(false);
   Get<Button>("McpRefresh").Click+=(s,e)=>Manage("inventory");
   Get<Button>("McpCheck").Click+=(s,e)=>Manage("updates");
   Get<Button>("CancelMcp").Click+=(s,e)=>Dismiss();
   Get<Button>("McpUpdateAll").Click+=(s,e)=>ConfirmBatch();
   Get<Button>("ApplyMcp").Click+=(s,e)=>Manage(suggested!=null?"suggestion":batchPending?"batch":removing?"remove":"upgrade",pending,suggested);
  }
  void Dismiss(){suggested=null;pending=null;batchPending=false;Get<Border>("ConfirmBox").Visibility=Visibility.Collapsed;}
  void SwitchMode(bool local){
   if(working||host.busy)return;
   if(local==managing)return;
   if(recommending)Recommendations(false);
   managing=local;Dismiss();
   Get<Grid>("InstalledPanel").Visibility=local?Visibility.Visible:Visibility.Collapsed;
   Get<StackPanel>("SearchHeader").Visibility=Get<Grid>("SearchResults").Visibility=local?Visibility.Collapsed:Visibility.Visible;
   foreach(var name in new[]{"ShowInstalled","ShowSearch"}){
    var button=Get<Button>(name);bool chosen=(name=="ShowInstalled")==local;
    button.Background=Ink(chosen?"#E0F5EF":"#FFFFFF");button.Foreground=Ink(chosen?"#086B5A":"#425974");
   }
   if(local)Manage("updates",automatic:true);
   else{Detail();Info("仅安装可信的包。安装后不会自动启用或重启服务。");}
  }
  void ConfirmBatch(){
   if(working||host.busy)return;
   Dismiss();
   var queue=installed.Where(x=>x.update).ToList();
   if(queue.Count==0)return;
   if(host.running&&queue.Any(x=>host.active.ContainsKey(x.key))){
    Info("待更新项正在使用，请先在启动台停止模型服务。",true);return;
   }
   batchPending=true;
   Txt("ConfirmText").Text="将逐项更新 "+queue.Count+" 个 MCP，单项失败后继续。\n"+
    String.Join("  ·  ",queue.Select(x=>x.title+"  "+x.version+" → "+x.latest));
   var ok=Get<Button>("ApplyMcp");
   ok.Content="确认全部更新";ok.Background=Ink("#087765");
   Get<Border>("ConfirmBox").Visibility=Visibility.Visible;
  }
  void Confirm(LocalMcp row,bool remove){
   if(working||host.busy)return;
   if(host.running&&host.active.ContainsKey(row.key)){
    Dismiss();Info("请先在启动台停止模型服务，再"+(remove?"卸载":"更新")+" "+row.title+"。",true);return;
   }
   batchPending=false;pending=row;removing=remove;
   Txt("ConfirmText").Text=remove?"卸载 "+row.title+"？"+row.scope+" 此操作会取消勾选。":
     "将 "+row.title+" 从 "+row.version+" 更新至 "+row.latest+"，保留启动参数和环境变量。";
   var ok=Get<Button>("ApplyMcp");
   ok.Content=remove?"确认卸载":"确认更新";ok.Background=Ink(remove?"#AD3C30":"#087765");
   Get<Border>("ConfirmBox").Visibility=Visibility.Visible;
  }
  static TextBlock Cell(string value,int column,string color){
   var text=new TextBlock{Text=value,ToolTip=value,VerticalAlignment=VerticalAlignment.Center,Foreground=Ink(color),FontSize=13,TextTrimming=TextTrimming.CharacterEllipsis,Margin=new Thickness(0,0,5,0)};
   Grid.SetColumn(text,column);return text;
  }
  void DrawRows(){
   if(recommending)DrawRecommendations();
   var stack=Get<StackPanel>("InstalledRows");stack.Children.Clear();
   int upgrades=installed.Count(x=>x.update);
   Get<Button>("McpUpdateAll").IsEnabled=upgrades>0;
   Txt("InstalledCount").Text="已安装 "+installed.Count+" 项    ·    已选 "+installed.Count(x=>host.active.ContainsKey(x.key))+" 项"+(upgrades>0?"    ·    "+upgrades+" 项可更新":"");
   foreach(var row in installed.OrderByDescending(r=>r.update)){
    var grid=new Grid{Margin=new Thickness(3,8,3,8)};
    grid.ColumnDefinitions.Add(new ColumnDefinition());
    foreach(var width in new[]{106,106,92,127})grid.ColumnDefinitions.Add(new ColumnDefinition{Width=new GridLength(width)});
    var desc=new StackPanel();var title=Cell(row.title,0,"#18283B");title.FontSize=14;title.FontWeight=FontWeights.DemiBold;title.ToolTip=row.name;
    desc.Children.Add(title);
    string provider=row.kind=="local"?"本地":row.kind=="github"?"GitHub":row.kind=="pypi"?"PyPI":"npm";
    var detail=Cell(provider+"   ·   "+(host.active.ContainsKey(row.key)?"已选":"未选"),0,"#627789");detail.FontSize=12;
    desc.Children.Add(detail);grid.Children.Add(desc);
    grid.Children.Add(Cell(row.version,1,"#354960"));grid.Children.Add(Cell(String.IsNullOrEmpty(row.latest)?"—":row.latest,2,"#354960"));
    var status=Cell(row.status,3,row.status.EndsWith("失败")?"#AC3527":row.update?"#087765":"#53697D");
    if(!String.IsNullOrEmpty(row.failure))status.ToolTip=row.failure;
    grid.Children.Add(status);
    var actions=new StackPanel{Orientation=Orientation.Horizontal,VerticalAlignment=VerticalAlignment.Center,HorizontalAlignment=HorizontalAlignment.Right};
    Grid.SetColumn(actions,4);grid.Children.Add(actions);
    foreach(bool remove in new[]{false,true}){
     var button=new Button{Content=remove?"卸载":"更新",FontSize=13,Padding=new Thickness(10,5,10,5),Margin=new Thickness(5,0,0,0),IsEnabled=remove||row.update,Foreground=Ink(remove?"#A53227":"#087765")};
     System.Windows.Automation.AutomationProperties.SetAutomationId(button,(remove?"Uninstall_":"Update_")+row.key);
     button.Click+=(s,e)=>Confirm(row,remove);actions.Children.Add(button);
    }
    stack.Children.Add(new Border{BorderBrush=Ink("#E6EDF0"),BorderThickness=new Thickness(0,1,0,0),Child=grid});
   }
  }
  async Task<string> ApplyOne(LocalMcp row,bool remove){
   if(await Task.Run(()=>host.Existing()!=null&&(host.active.ContainsKey(row.key)||host.LoadedTools().Contains(row.key))))
    throw new Exception("请先停止模型服务。");
   // Each successful update replaces the catalog. Use its current revision for the next item.
   var data=await Worker(new {action=remove?"remove":"upgrade",key=row.key,version=row.latest,folder=host.ModelsRoot,
     sources=host.sources,catalogHash=Fingerprint(host.source),activeHash=Fingerprint(host.original)});
   host.RefreshMcpCatalog();
   if(remove)installed.Remove(row);
   else{row.version=row.latest;row.scope=(string)data["scope"];row.update=false;row.status="已最新";row.failure=null;}
   return (string)data["notice"];
  }
  async Task ApplyBatch(){
   var queue=installed.Where(x=>x.update).ToList();
   var failures=new List<string>();var warnings=new List<string>();
   for(int i=0;i<queue.Count;i++){
    var row=queue[i];
    progressPrefix="["+ (i+1)+" / "+queue.Count+"]  "+row.title+"  ·  ";
    row.status="更新中";DrawRows();Info(progressPrefix+"正在核对版本…");
    try{
     var notice=await ApplyOne(row,false);
     if(!String.IsNullOrEmpty(notice))warnings.Add(row.title+"："+notice);
    }catch(Exception ex){
     host.Record("MCP",row.title+" · "+ex.GetBaseException().Message,true);failures.Add(row.title);row.status="更新失败";row.failure=ex.GetBaseException().Message;
    }finally{progressPrefix="";}
   }
   Info("更新完成，成功 "+(queue.Count-failures.Count)+" 项，失败 "+failures.Count+" 项。"+
    (failures.Count>0?"失败项："+String.Join("、",failures.Take(4))+"。悬停查看原因，可再次更新。":"")+
    (warnings.Count>0?warnings[0]:""),failures.Count>0||warnings.Count>0);
  }
  async void Manage(string action,LocalMcp target=null,List<Package> packages=null,bool automatic=false){
   if(working||host.busy)return;
   bool change=action=="suggestion"||action=="remove"||action=="upgrade"||action=="batch";
   if((action=="remove"||action=="upgrade")&&target==null)return;
   Dismiss();working=true;
   if(change)host.Lock(true);
   Get<Grid>("InstalledPanel").IsEnabled=Get<Button>("ShowSearch").IsEnabled=Get<Button>("ShowInstalled").IsEnabled=false;
   Get<ProgressBar>("Working").Visibility=Visibility.Visible;
   try{
    Info(automatic?"正在读取已安装的 MCP 和更新记录…":action=="updates"?"正在检查 npm、PyPI 和 GitHub 发布版本…":change?"正在核对服务状态…":"正在读取本地 MCP…");
    if(change){
     if(action=="suggestion")await InstallSuggestions(packages);
     else if(action=="batch")await ApplyBatch();
     else{
      var notice=await ApplyOne(target,action=="remove");
      Info((action=="remove"?"已卸载 ":"已更新 ")+target.title+"。"+notice);
     }
     foreach(var item in results.Items.OfType<Package>())item.state=Installed(item)?"已安装":item.requires==""?"":"需配置";
     results.Items.Refresh();
    }else if(action=="resolve"){await PreviewSuggestions(packages);return;}else{
     var data=await Worker(new {action=action,automatic=automatic,sources=host.sources});
     installed=codec.ConvertToType<List<LocalMcp>>(data["rows"]);
     int failed=installed.Count(x=>x.status=="检查失败");
     string note=data.ContainsKey("note")?(string)data["note"]:"";
     Info(action=="updates"?(data.ContainsKey("unchecked")?note:note+installed.Count(x=>x.update)+" 项可更新。"+(failed>0?failed+" 项查询失败，请重试。":"")):
      "检查更新不会安装新版本。更新或卸载正在使用的 MCP 前，请先停止模型服务。",failed>0);
    }
    DrawRows();
   }catch(Exception ex){Info(ex.GetBaseException().Message,true);}
   finally{
    working=false;if(change)host.Lock(false);
    Get<Grid>("InstalledPanel").IsEnabled=Get<Button>("ShowSearch").IsEnabled=Get<Button>("ShowInstalled").IsEnabled=true;
    Get<ProgressBar>("Working").Visibility=Visibility.Collapsed;
   }
  }
  async Task<Map> Worker(object request){
    var file=Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"mcp_store.py");
    var si=new ProcessStartInfo("python.exe","-I -u \""+file+"\""){WorkingDirectory=host.root,UseShellExecute=false,CreateNoWindow=true,RedirectStandardInput=true,RedirectStandardOutput=true,RedirectStandardError=true};
    using(var p=Process.Start(si)){
     var errors=p.StandardError.ReadToEndAsync();
     var bytes=utf.GetBytes(codec.Serialize(request)+"\n");
     p.StandardInput.BaseStream.Write(bytes,0,bytes.Length);p.StandardInput.Close();
     string line;Map final=null;
     while((line=await p.StandardOutput.ReadLineAsync())!=null){
      var data=codec.Deserialize<Map>(line);
      if(data.ContainsKey("progress"))Info(progressPrefix+(string)data["progress"]);else final=data;
     }
     var err=await errors;
     if(final==null)throw new IOException("下载器未返回结果。"+err.Substring(0,Math.Min(140,err.Length)));
     if(final.ContainsKey("error"))throw new IOException((string)final["error"]);
     return final;
    }
  }
  async void Run(bool install){
   if(working||host.busy)return;
   var item=Current;
   if(install&&(item==null||Installed(item)))return;

   if(!install&&query.Text.Trim()==""){Info("请输入搜索关键词。",true);query.Focus();return;}
   working=true;
   try{
    if(install)host.Lock(true);else Clear();
    Get<Button>("ShowInstalled").IsEnabled=Get<Button>("ShowSearch").IsEnabled=false;
    Get<Button>("GoHome").IsEnabled=!install;
    Get<DockPanel>("QueryLine").IsEnabled=Get<StackPanel>("Quick").IsEnabled=results.IsEnabled=Install.IsEnabled=false;
    Get<ProgressBar>("Working").Visibility=Visibility.Visible;
    if(install){
     await InstallPackage(item);
     results.Items.Refresh();
    }else{
     Info("正在搜索在线目录…");
     string term=query.Text.Trim();
     registry=host.sources.registry;
     foreach(string id in new[]{"registry","npm","pypi"})
      if(term.StartsWith(id+":",StringComparison.OrdinalIgnoreCase)){registry=id;term=term.Substring(id.Length+1).Trim();break;}
     var final=await Worker(new {action="search",term=term,source=registry,sources=host.sources});
     var items=codec.ConvertToType<List<Package>>(final["items"]);
     foreach(var found in items)found.state=Installed(found)?"已安装":found.requires==""?"":"需配置";
     if(registry=="registry")items=items.OrderByDescending(x=>x.state=="已安装").ToList();
     results.ItemsSource=items;Txt("Hits").Text=items.Count+" 项";
     Txt("Empty").Visibility=items.Count>0?Visibility.Collapsed:Visibility.Visible;
     Txt("Empty").Text="没有匹配的本地服务";
     if(items.Count>0){results.SelectedIndex=0;results.ScrollIntoView(items[0]);}
     Info(items.Count==0?"请尝试其他关键词，或切换到 npm / PyPI。":"仅安装可信的包。安装后不会自动启用或重启服务。");
    }
   }catch(Exception ex){Info(ex.GetBaseException().Message,true);}
   finally{
    working=false;if(install)host.Lock(false);
    Get<Button>("ShowInstalled").IsEnabled=Get<Button>("ShowSearch").IsEnabled=true;
    Get<Button>("GoHome").IsEnabled=true;
    Get<DockPanel>("QueryLine").IsEnabled=Get<StackPanel>("Quick").IsEnabled=results.IsEnabled=true;
    Get<ProgressBar>("Working").Visibility=Visibility.Collapsed;Detail();
   }
  }
 }
}

