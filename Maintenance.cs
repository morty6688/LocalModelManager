using System;
using System.IO;
using System.Collections.Generic;
using Microsoft.Win32;
using Microsoft.Win32.SafeHandles;
using System.Runtime.InteropServices;
using System.Text;
using System.Linq;
using System.Diagnostics;
using System.Threading.Tasks;
using System.Windows.Controls;
using System.Windows;
using System.Web.Script.Serialization;

partial class Picker {
 class MaintenanceSettings {
  public bool StopOnGame{get;set;}
  public bool ResumeAfterGame{get;set;}
  public string GameNames{get;set;}
  public string[] GamePaths{get;set;}
  public string[] DisabledGames{get;set;}
  public MaintenanceSettings Copy(){return (MaintenanceSettings)MemberwiseClone();}
  public int Idle{get;set;}
  public int Days{get;set;}
  public bool Install{get;set;}
  public DateTime Last{get;set;}
  public string Latest{get;set;}
  public MaintenanceSettings(){Days=1;}
 }
 class UpdateInfo {
  public string error{get;set;}
  public string digest{get;set;}
  public string tag{get;set;}
  public bool newer{get;set;}
 }
 MaintenanceSettings maintenance=new MaintenanceSettings();
 string MaintenanceFile{get{return SettingFile("maintenance.json");}}
 static readonly string installDir=AppDomain.CurrentDomain.BaseDirectory;
 static readonly string currentVersion=typeof(Picker).Assembly.GetName().Version.ToString(3);
 readonly int[] idleChoices={0,1,5,10,15,30,60,120};
 readonly int[] dayChoices={1,7,0};
 bool updating,manualInstall;
 string pendingDigest,updateNote;
 Button checkApp,installApp;
 TextBlock appStatus,idleStatus;
 int idlePid;
 double idleInput,idleOutput;
 readonly Stopwatch idleClock=new Stopwatch();
 void ResetIdle(){
  idleClock.Reset();idlePid=0;
  if(idleStatus!=null)idleStatus.Text=maintenance.Idle==0?"默认关闭。卸载仅停止推理服务，管理器保持运行。":"仅在管理器运行时计时。请求活动、队列或统计不可用时重新计时。";
 }
 static bool Quiet(Performance.Sample sample){
  return sample.metrics&&sample.hasActivity&&sample.active==0&&sample.queue==0;
 }
 Performance.Sample IdleSample(){
  var sample=new Performance.Sample();sample.ReadCounters(Get("metrics"));return sample;
 }
 bool idleChecking;
 async void PollIdle(){
  if(idleChecking)return;
  if(maintenance.Idle<=0||!chatReady||pid==0||busy||checking||shutdown){ResetIdle();return;}
  idleChecking=true;int id=pid;
  try{
   var sample=await Task.Run(()=>IdleSample());
   if(shutdown||busy||!chatReady||id!=pid||maintenance.Idle<=0||!Quiet(sample)){ResetIdle();return;}
   if(idlePid!=id||idleInput!=sample.input||idleOutput!=sample.tokens){
    idlePid=id;idleInput=sample.input;idleOutput=sample.tokens;idleClock.Restart();
   }
   double left=maintenance.Idle*60-idleClock.Elapsed.TotalSeconds;
   if(idleStatus!=null)idleStatus.Text="当前服务空闲，约 "+Math.Max(0,Math.Ceiling(left))+" 秒后卸载。收到请求后重新计时。";
   if(left>0||checking)return;
   ResetIdle();
   // Check the same process and its counters again immediately before stopping.
   Lock(true);
   try{
    bool stopped=await Task.Run(()=>{
     var service=Existing();if(service==null||service.Process.Id!=id)return false;
     var fresh=IdleSample();
     if(!Quiet(fresh)||fresh.input!=sample.input||fresh.tokens!=sample.tokens)return false;
     Stop(service.Process);return true;
    });
    if(stopped){Record("服务","已按空闲策略卸载模型。");Message("已自动卸载空闲模型。");}
   }catch(Exception ex){Record("服务","空闲卸载失败："+ex.Message,true);}
   await Refresh(false,true);Lock(false);
  }catch(Exception){ResetIdle();}
  finally{idleChecking=false;}
 }
 // Windows maintains per-user paths for games it has seen. Match the complete
 // path, since names such as game.exe and Client.exe are shared by many apps.
 static string[] GameFiles(string text){
  return (text??"").Split(',', ';','，','；','\r','\n').Select(s=>s.Trim()).Where(s=>s.Length>0)
   .Select(s=>s.EndsWith(".exe",StringComparison.OrdinalIgnoreCase)?s:s+".exe").Distinct(SamePath).ToArray();
 }
 static HashSet<string> WindowsGames(){
  var paths=new HashSet<string>(SamePath);
  try{
   using(var root=Registry.CurrentUser.OpenSubKey(@"System\GameConfigStore\Children")){
    if(root!=null)foreach(string key in root.GetSubKeyNames()){
     using(var game=root.OpenSubKey(key)){
      var path=game==null?null:game.GetValue("MatchedExeFullPath") as string;
      if(!String.IsNullOrEmpty(path))paths.Add(path);
     }
    }
   }
  }catch(UnauthorizedAccessException){}catch(System.Security.SecurityException){}catch(IOException){}
  return paths;
 }
 static HashSet<string> GameSet(string[] values){
  return new HashSet<string>((values??new string[0]).Where(x=>!String.IsNullOrWhiteSpace(x)),SamePath);
 }
 Dictionary<string,string> steamGames=new Dictionary<string,string>(SamePath);
 Task steamScan;
 readonly Stopwatch steamAge=new Stopwatch();
 Action steamChanged;
 Task SyncSteam(bool force){
  if(steamScan!=null&&!steamScan.IsCompleted)return steamScan;
  if(!force&&steamAge.IsRunning&&steamAge.Elapsed.TotalMinutes<1)return Task.FromResult(false);
  return steamScan=ReadSteamGames();
 }
 async Task ReadSteamGames(){
  try{
   var next=await Task.Run(()=>SteamGames.Scan());
   if(shutdown)return;
   bool changed=next.Count!=steamGames.Count||next.Any(pair=>!steamGames.ContainsKey(pair.Key)||steamGames[pair.Key]!=pair.Value);
   steamGames=next;
   if(changed&&steamChanged!=null)steamChanged();
  }catch(Exception ex){Record("服务","Steam 游戏扫描失败："+ex.Message,true);}
  finally{steamAge.Restart();}
 }
 // Only request limited query access. Skip inaccessible paths for this poll.
 [DllImport("kernel32.dll")]
 static extern SafeFileHandle OpenProcess(uint access,bool inherit,int processId);
 [DllImport("kernel32.dll",CharSet=CharSet.Unicode)]
 static extern bool QueryFullProcessImageName(SafeFileHandle handle,uint flags,StringBuilder path,ref int length);
 static string GameImagePath(int processId){
  const uint QueryLimitedInformation=0x1000;
  using(var handle=OpenProcess(QueryLimitedInformation,false,processId)){
   if(handle.IsInvalid)return null;
   int length=32768;
   var path=new StringBuilder(length);
   return QueryFullProcessImageName(handle,0,path,ref length)?path.ToString():null;
  }
 }
 static Dictionary<int,string> RunningGames(MaintenanceSettings settings,Dictionary<string,string> steam){
  var games=new Dictionary<int,string>();
  var disabled=GameSet(settings.DisabledGames);
  var extra=GameSet(GameFiles(settings.GameNames));
  var paths=WindowsGames();
  paths.UnionWith(steam.Keys);paths.UnionWith(GameSet(settings.GamePaths));
  paths.ExceptWith(disabled);extra.ExceptWith(disabled);
  var candidates=new HashSet<string>(paths.Select(p=>Path.GetFileName(p)),SamePath);
  candidates.UnionWith(extra);
  if(candidates.Count==0)return games;
  int session;
  using(var self=Process.GetCurrentProcess())session=self.SessionId;
  foreach(var process in Process.GetProcesses()){
   using(process)try{
    string file=process.ProcessName+".exe";
    if(!candidates.Contains(file)||process.SessionId!=session)continue;
    if(extra.Contains(file)&&!disabled.Any(x=>SamePath.Equals(Path.GetFileName(x),file))){
     games[process.Id]=file;continue;
    }
    string path=GameImagePath(process.Id);
    if(String.IsNullOrEmpty(path))continue;
    if(!disabled.Contains(path)&&(extra.Contains(file)||paths.Contains(path)))games[process.Id]=file;
   }catch(InvalidOperationException){}catch(System.ComponentModel.Win32Exception){}catch(NotSupportedException){}
  }
  return games;
 }
 // Only the successful game-stop path can arm a resume. Never persist this
 // one-shot snapshot or infer it from a stopped service at startup.
 Options gameResume;
 TextBlock gameResumeStatus;
 void SetGameResume(Options snapshot){
  gameResume=snapshot;
  if(gameResumeStatus!=null)gameResumeStatus.Text=snapshot==null?
   "仅恢复本次因游戏自动停止的模型。所有勾选的游戏退出后生效，手动停止和空闲卸载不恢复。":
   "等待游戏退出，随后恢复 "+Short(snapshot.FileName)+" · "+Length(snapshot.Context)+"。取消勾选可放弃本次恢复。";
 }
 async Task ResumeGameModel(){
  var snapshot=gameResume;
  SetGameResume(null);
  var keys=active.Keys.ToArray();
  Lock(true);State("正在恢复");Message("游戏已退出，正在恢复 "+Short(snapshot.FileName)+"…");
  string result;bool failed=false;
  try{
   await Task.Run(()=>{
    if(Existing()!=null)throw new IOException("已有运行中的服务。");
    if(File.ReadAllText(config)!=original||File.ReadAllText(catalogPath)!=source)
     throw new IOException("MCP 配置已在外部更改，请手动启动。");
    ValidateFile(snapshot.FileName);
    Start(snapshot.LiveArgs,keys,snapshot);
   });
   result="游戏已退出，已恢复 "+Short(snapshot.FileName)+" · "+Length(snapshot.Context)+"。";
  }catch(Exception ex){failed=true;result="游戏退出后恢复模型失败："+ex.Message;}
  try{await Refresh(false,true);}finally{Lock(false);}
  Message(result,failed);Record("服务",result,failed);
 }
 HashSet<int> handledGames=new HashSet<int>();
 bool gameChecking;
 async Task PollGame(){
  if(gameChecking||busy||checking||shutdown)return;
  if(!maintenance.StopOnGame&&(preferences==null||!preferences.IsVisible))return;
  gameChecking=true;
  var settings=maintenance;int id=pid;
  try{
   await SyncSteam(false);
   if(!settings.StopOnGame||shutdown||busy||maintenance!=settings||id!=pid)return;
   if(!running&&gameResume==null)return;
   var pending=gameResume;
   var steam=steamGames;
   var games=await Task.Run(()=>RunningGames(settings,steam));
   if(shutdown||busy||checking||maintenance!=settings||pid!=id||pending!=gameResume)return;
   handledGames.IntersectWith(games.Keys);
   if(!running){
    if(pending!=null&&settings.ResumeAfterGame&&games.Count==0)await ResumeGameModel();
    return;
   }
   var first=games.FirstOrDefault(pair=>!handledGames.Contains(pair.Key));
   if(first.Value==null)return;
   // Allow an explicit model restart while the same game is still open.
   handledGames.UnionWith(games.Keys);
   ResetIdle();
   Record("服务","检测到游戏 "+first.Value+"，自动停止模型。");
   Run(true,true);
  }catch(Exception ex){Record("服务","检测游戏失败："+ex.Message,true);}
  finally{gameChecking=false;}
 }
 void BindGameList(UserControl view,Action<string> notice,Action<string> error){
  var search=(TextBox)view.FindName("GameSearch");
  var input=(TextBox)view.FindName("GameNames");
  var rows=(StackPanel)view.FindName("GameRows");
  var count=(TextBlock)view.FindName("GameCount");
  var scroll=(ScrollViewer)view.FindName("GameScroll");
  var enabledTab=(Button)view.FindName("EnabledGamesTab");
  var disabledTab=(Button)view.FindName("DisabledGamesTab");
  bool showDisabled=false;
  var system=WindowsGames();
  Action render=null;
  Action<MaintenanceSettings> commit=next=>{
   try{
    SaveResourceFile(MaintenanceFile,next);maintenance=next;
    notice("游戏进程设置已保存。");
   }catch(Exception ex){error(ex.Message);}
   render();
  };
  render=()=>{
   rows.Children.Clear();
   var custom=GameSet(maintenance.GamePaths);
   var disabled=GameSet(maintenance.DisabledGames);
   var all=GameSet(GameFiles(maintenance.GameNames));
   all.UnionWith(custom);all.UnionWith(system);all.UnionWith(steamGames.Keys);
   int off=all.Count(disabled.Contains);
   enabledTab.Content="已启用  "+(all.Count-off);
   disabledTab.Content="已禁用  "+off;
   foreach(var tab in new[]{enabledTab,disabledTab}){
    bool selected=tab==(showDisabled?disabledTab:enabledTab);
    tab.Background=Ink(selected?"#E0F5EF":"#FFFFFF");
    tab.Foreground=Ink(selected?"#086B5A":"#41586D");
    tab.FontWeight=selected?FontWeights.DemiBold:FontWeights.Normal;
   }
   string filter=search.Text.Trim();
   foreach(string key in all.OrderByDescending(k=>custom.Contains(k)||!Path.IsPathRooted(k)).ThenBy(k=>Path.GetFileName(k),SamePath).ThenBy(k=>k,SamePath)){
    if(disabled.Contains(key)!=showDisabled)continue;
    string title;
    bool fromSteam=steamGames.TryGetValue(key,out title);
    if(key.IndexOf(filter,StringComparison.OrdinalIgnoreCase)<0&&(!fromSteam||title.IndexOf(filter,StringComparison.OrdinalIgnoreCase)<0))continue;
    bool manual=custom.Contains(key)||!Path.IsPathRooted(key);
    bool byName=!Path.IsPathRooted(key);
    var row=new DockPanel{Margin=new Thickness(0,4,6,5)};
    var check=new CheckBox{IsChecked=!disabled.Contains(key),VerticalAlignment=VerticalAlignment.Center,Margin=new Thickness(0,0,9,0)};
    System.Windows.Automation.AutomationProperties.SetName(check,key);
    RoutedEventHandler toggle=(s,e)=>{
     var next=maintenance.Copy();
     if(check.IsChecked==true)disabled.Remove(key);else disabled.Add(key);
     next.DisabledGames=disabled.ToArray();commit(next);
    };
    check.Checked+=toggle;check.Unchecked+=toggle;
    row.Children.Add(check);
    if(manual){
     var remove=new Button{Content="移除",Padding=new Thickness(9,3,9,3),VerticalAlignment=VerticalAlignment.Center,Margin=new Thickness(8,0,0,0)};
     remove.Click+=(s,e)=>{
      var next=maintenance.Copy();
      custom.Remove(key);next.GamePaths=custom.ToArray();
      next.GameNames=String.Join("; ",GameFiles(next.GameNames).Where(f=>!SamePath.Equals(f,key)));
      if(!system.Contains(key)&&!steamGames.ContainsKey(key))disabled.Remove(key);
      next.DisabledGames=disabled.ToArray();commit(next);
     };
     DockPanel.SetDock(remove,Dock.Right);row.Children.Add(remove);
    }
    var source=new TextBlock{Text=byName?"按名称":manual?"手动添加":fromSteam?"Steam":"Windows",Foreground=Ink("#53697D"),FontSize=12,VerticalAlignment=VerticalAlignment.Center,Margin=new Thickness(8,0,0,0)};
    DockPanel.SetDock(source,Dock.Right);row.Children.Add(source);
    var info=new StackPanel{ToolTip=fromSteam?title+"\n"+key:key};
    info.Children.Add(new TextBlock{Text=(fromSteam?title+"  ·  ":"")+Path.GetFileName(key),FontWeight=FontWeights.DemiBold,TextTrimming=TextTrimming.CharacterEllipsis});
    info.Children.Add(new TextBlock{Text=byName?"匹配所有同名进程":key,Foreground=Ink("#53697D"),FontSize=12,TextTrimming=TextTrimming.CharacterEllipsis});
    row.Children.Add(info);rows.Children.Add(row);
   }
   count.Text="共 "+all.Count+" 项   ·   Steam "+steamGames.Count+(filter.Length==0?"":"   ·   匹配 "+rows.Children.Count);
   if(rows.Children.Count==0)rows.Children.Add(new TextBlock{Text=filter.Length>0?"当前标签下没有匹配的游戏进程。":showDisabled?"暂无已禁用的游戏。":all.Count==0?"暂无游戏，点击「浏览添加」选择游戏程序。":"所有游戏均已禁用，可切换到「已禁用」重新勾选。",Margin=new Thickness(0,8,0,8),Foreground=Ink("#53697D")});
  };
  Action<bool> selectTab=disabled=>{showDisabled=disabled;scroll.ScrollToTop();render();};
  enabledTab.Click+=(s,e)=>selectTab(false);
  disabledTab.Click+=(s,e)=>selectTab(true);
  steamChanged=()=>{if(view.IsVisible)render();};
  Action refresh=async ()=>{system=WindowsGames();render();await SyncSteam(true);};
  view.IsVisibleChanged+=(s,e)=>{if(view.IsVisible)refresh();};
  ((Button)view.FindName("RefreshGames")).Click+=(s,e)=>refresh();
  search.TextChanged+=(s,e)=>{scroll.ScrollToTop();render();};
  Action<string[],bool> add=(values,byName)=>{
   var next=maintenance.Copy();
   var disabled=GameSet(next.DisabledGames);
   var files=GameSet(byName?GameFiles(next.GameNames):next.GamePaths);
   foreach(string value in values){
    if(byName||(!system.Contains(value)&&!steamGames.ContainsKey(value)))files.Add(value);
    disabled.Remove(value);
   }
   next.DisabledGames=disabled.ToArray();
   if(byName)next.GameNames=String.Join("; ",files);else next.GamePaths=files.ToArray();
   commit(next);
   if(maintenance==next){input.Clear();search.Clear();selectTab(false);}
  };
  ((Button)view.FindName("BrowseGames")).Click+=(s,e)=>{
   try{
    var dialog=new OpenFileDialog{Title="选择游戏主程序（可多选）",Filter="游戏程序 (*.exe)|*.exe",Multiselect=true,CheckFileExists=true};
    if(dialog.ShowDialog(w)!=true)return;
    if(dialog.FileNames.Any(f=>!f.EndsWith(".exe",StringComparison.OrdinalIgnoreCase)))throw new ArgumentException("请选择 .exe 文件。");
    add(dialog.FileNames,false);
   }catch(Exception ex){error(ex.Message);}
  };
  Action addNames=()=>{
   var files=GameFiles(input.Text);
   if(files.Length==0||files.Any(f=>f.Length<=4||f.IndexOfAny(Path.GetInvalidFileNameChars())>=0)){
    error("请填写游戏进程名，例如 Game.exe，不要填写路径或通配符。");return;
   }
   add(files,true);
  };
  ((Button)view.FindName("AddGameNames")).Click+=(s,e)=>addNames();
  input.KeyDown+=(s,e)=>{if(e.Key==System.Windows.Input.Key.Enter){addNames();e.Handled=true;}};
  render();
 }
 void SetupMaintenance(){
  try{
   if(File.Exists(MaintenanceFile))maintenance=json.Deserialize<MaintenanceSettings>(File.ReadAllText(MaintenanceFile))??new MaintenanceSettings();
   if(!idleChoices.Contains(maintenance.Idle))maintenance.Idle=0;
   if(!dayChoices.Contains(maintenance.Days))maintenance.Days=0;
   var result=Path.Combine(installDir,".update-result");
   if(File.Exists(result)){
    string msg=File.ReadAllText(result);File.Delete(result);
    updateNote=msg=="ok"?"上次更新安装成功。":"上次更新未完成："+msg;
    Record("更新",updateNote,msg!="ok");
   }
  }catch(Exception ex){Record("设置",ex.Message,true);}
  var schedule=new System.Windows.Threading.DispatcherTimer{Interval=TimeSpan.FromMinutes(30)};
  schedule.Tick+=(s,e)=>{if(!busy)CheckManager(false,false);};
  schedule.Start();
  w.Closed+=(s,e)=>{
   schedule.Stop();
   if(pendingDigest==null||(!manualInstall&&!maintenance.Install))return;
   try{
    var psi=UpdateProcess();
    psi.Arguments+=" install "+Process.GetCurrentProcess().Id+" "+pendingDigest;
    using(var helper=Process.Start(psi)){}
   }catch(Exception ex){Record("更新",ex.Message,true);}
  };
 }
 void BindMaintenance(UserControl view,Action<string> notice,Action<string> error){
  var game=(CheckBox)view.FindName("StopOnGame");
  var resume=(CheckBox)view.FindName("ResumeAfterGame");
  gameResumeStatus=(TextBlock)view.FindName("GameResumeStatus");
  SetGameResume(gameResume);
  BindGameList(view,notice,error);
  var idle=(ComboBox)view.FindName("IdleAfter");
  var freq=(ComboBox)view.FindName("AppFrequency");
  var auto=(CheckBox)view.FindName("AutoInstall");
  appStatus=(TextBlock)view.FindName("AppStatus");idleStatus=(TextBlock)view.FindName("IdleStatus");
  checkApp=(Button)view.FindName("CheckApp");installApp=(Button)view.FindName("InstallApp");
  ((TextBlock)view.FindName("AppVersion")).Text="管理器更新   ·   v"+currentVersion;
  foreach(var n in idleChoices)idle.Items.Add(n==0?"关闭":n+" 分钟");
  bool syncing=false;
  Action sync=()=>{
   syncing=true;game.IsChecked=maintenance.StopOnGame;
   resume.IsEnabled=maintenance.StopOnGame;resume.IsChecked=maintenance.ResumeAfterGame;
   idle.SelectedIndex=Array.IndexOf(idleChoices,maintenance.Idle);
   freq.SelectedIndex=Array.IndexOf(dayChoices,maintenance.Days);auto.IsChecked=maintenance.Install;syncing=false;
  };
  sync();ShowUpdate();
  idleStatus.Text=maintenance.Idle==0?"关闭后不会自动停止服务。":"收到请求或统计不可用时重新计时。";
  Action save=()=>{
   if(syncing)return;
   try{
    var next=maintenance.Copy();
    next.ResumeAfterGame=resume.IsChecked==true;
    next.StopOnGame=game.IsChecked==true;next.Idle=idleChoices[idle.SelectedIndex];
    next.Days=dayChoices[freq.SelectedIndex];next.Install=auto.IsChecked==true;
    SaveResourceFile(MaintenanceFile,next);
    bool gameChanged=next.StopOnGame!=maintenance.StopOnGame||next.ResumeAfterGame!=maintenance.ResumeAfterGame;
    if(next.StopOnGame!=maintenance.StopOnGame)handledGames.Clear();
    resume.IsEnabled=next.StopOnGame;
    if(!next.StopOnGame||!next.ResumeAfterGame)SetGameResume(null);
    bool idleChanged=maintenance.Idle!=next.Idle;
    bool fetchNow=next.Install&&!maintenance.Install&&HasNewVersion();
    maintenance=next;if(idleChanged)ResetIdle();
    if(!maintenance.Install&&!manualInstall)pendingDigest=null;
    notice("设置已保存。");ShowUpdate();if(!idleChanged&&!gameChanged)CheckManager(fetchNow,false);
   }catch(Exception ex){error(ex.Message);sync();}
  };
  resume.Checked+=(s,e)=>save();resume.Unchecked+=(s,e)=>save();
  game.Checked+=(s,e)=>save();game.Unchecked+=(s,e)=>save();
  idle.SelectionChanged+=(s,e)=>save();freq.SelectionChanged+=(s,e)=>save();
  auto.Checked+=(s,e)=>save();auto.Unchecked+=(s,e)=>save();
  checkApp.Click+=(s,e)=>CheckManager(true,false);
  installApp.Click+=(s,e)=>{
   if(pendingDigest!=null){pendingDigest=null;manualInstall=false;updateNote="已取消本次安装。";ShowUpdate();}
   else CheckManager(true,true);
  };
 }
 bool HasNewVersion(){
  Version v;return Version.TryParse((maintenance.Latest??"").TrimStart('v'),out v)&&v>new Version(currentVersion);
 }
 void ShowUpdate(){
  if(appStatus==null)return;
  checkApp.IsEnabled=!updating;
  installApp.IsEnabled=!updating&&(pendingDigest!=null||HasNewVersion());
  installApp.Content=pendingDigest!=null?"取消本次安装":"下载并在退出时安装";
  appStatus.Text=updating?"正在连接 GitHub，检查版本或下载更新…":pendingDigest!=null?"已验证 "+maintenance.Latest+"，完全退出管理器后安装。下次打开生效。":
    updateNote??(maintenance.Latest==null?"尚未检查。":(HasNewVersion()?"有新版本 "+maintenance.Latest:"已是最新版本")+"   ·   上次检查 "+maintenance.Last.ToLocalTime().ToString("MM-dd HH:mm"));
 }
 static ProcessStartInfo UpdateProcess(){
  return new ProcessStartInfo("python.exe","-I \""+Path.Combine(installDir,"updater.py")+"\""){UseShellExecute=false,CreateNoWindow=true,WorkingDirectory=installDir};
 }
 static UpdateInfo FetchUpdate(string request){
  var psi=UpdateProcess();psi.RedirectStandardInput=psi.RedirectStandardOutput=true;
  using(var child=Process.Start(psi)){
   using(var input=child.StandardInput)input.Write(request);
   var read=child.StandardOutput.ReadToEndAsync();
   if(!child.WaitForExit(120000)){child.Kill();throw new Exception("检查或下载超时。");}
   var result=new JavaScriptSerializer().Deserialize<UpdateInfo>(read.Result);
   if(result==null||child.ExitCode!=0)throw new Exception("请检查 Python 3.12+ 和 updater.py。");
   if(result.error!=null)throw new Exception(result.error);
   return result;
  }
 }
 async void CheckManager(bool force,bool manual){
  if(updating||busy||shutdown||(!force&&(pendingDigest!=null||maintenance.Days==0||DateTime.UtcNow-maintenance.Last<TimeSpan.FromDays(maintenance.Days))))return;
  updating=true;ShowUpdate();
  try{
   string request=json.Serialize(new{current=currentVersion,prefs=sources,download=manual||maintenance.Install});
   var result=await Task.Run(()=>FetchUpdate(request));
   if(shutdown||busy)return;
   maintenance.Last=DateTime.UtcNow;maintenance.Latest=result.tag;
   if(result.digest!=null&&(manual||maintenance.Install)){
    pendingDigest=result.digest;manualInstall=manual;
   }
   updateNote=null;
   SaveResourceFile(MaintenanceFile,maintenance);
   Record("更新","管理器最新正式版 "+result.tag+(pendingDigest!=null?"，已安排退出时安装。":""));
  }catch(Exception ex){updateNote="检查或下载失败："+ex.Message;Record("更新",updateNote,true);}
  finally{updating=false;ShowUpdate();}
 }
}
