using System;
using System.IO;
using System.Linq;
using System.Diagnostics;
using System.Threading.Tasks;
using System.Windows.Controls;
using System.Web.Script.Serialization;

partial class Picker {
 class MaintenanceSettings {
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
  var idle=(ComboBox)view.FindName("IdleAfter");
  var freq=(ComboBox)view.FindName("AppFrequency");
  var auto=(CheckBox)view.FindName("AutoInstall");
  appStatus=(TextBlock)view.FindName("AppStatus");idleStatus=(TextBlock)view.FindName("IdleStatus");
  checkApp=(Button)view.FindName("CheckApp");installApp=(Button)view.FindName("InstallApp");
  ((TextBlock)view.FindName("AppVersion")).Text="管理器更新   ·   v"+currentVersion;
  foreach(var n in idleChoices)idle.Items.Add(n==0?"关闭":n+" 分钟");
  bool syncing=false;
  Action sync=()=>{
   syncing=true;idle.SelectedIndex=Array.IndexOf(idleChoices,maintenance.Idle);
   freq.SelectedIndex=Array.IndexOf(dayChoices,maintenance.Days);auto.IsChecked=maintenance.Install;syncing=false;
  };
  sync();ShowUpdate();
  idleStatus.Text=maintenance.Idle==0?"关闭后不会自动停止服务。":"收到请求或统计不可用时重新计时。";
  Action save=()=>{
   if(syncing)return;
   try{
    var next=new MaintenanceSettings{Idle=idleChoices[idle.SelectedIndex],Days=dayChoices[freq.SelectedIndex],Install=auto.IsChecked==true,Last=maintenance.Last,Latest=maintenance.Latest};
    SaveResourceFile(MaintenanceFile,next);
    bool idleChanged=maintenance.Idle!=next.Idle;
    bool fetchNow=next.Install&&!maintenance.Install&&HasNewVersion();
    maintenance=next;if(idleChanged)ResetIdle();
    if(!maintenance.Install&&!manualInstall)pendingDigest=null;
    notice("设置已保存。");ShowUpdate();if(!idleChanged)CheckManager(fetchNow,false);
   }catch(Exception ex){error(ex.Message);sync();}
  };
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
