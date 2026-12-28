using System;
using System.IO;
using System.Threading;
using System.Windows;
using System.Windows.Controls;
using Microsoft.Win32;
using Forms=System.Windows.Forms;
using Drawing=System.Drawing;

partial class Picker {
 const string WakeName=@"Local\LocalModelManager_Wake_18080";
 const string RunKey=@"Software\Microsoft\Windows\CurrentVersion\Run";
 const string RunEntry="LocalModelManager";
 static string LoginCommand{get{return "\""+System.Reflection.Assembly.GetExecutingAssembly().Location+"\" --startup";}}
 class StartupOptions {
  public bool Tray{get;set;}
  public bool CloseToTray{get;set;}
  public bool MinimizeToTray{get;set;}
  public bool StartHidden{get;set;}
  public bool AutoModel{get;set;}
  public StartupOptions(){Tray=true;}
 }
 StartupOptions startup=new StartupOptions();
 Forms.NotifyIcon trayIcon;
 Forms.ContextMenuStrip trayMenu;
 Drawing.Icon iconImage;
 EventWaitHandle wake;
 RegisteredWaitHandle watcher;
 bool exiting,started,shutdown;
 WindowState restoreState=WindowState.Normal;
 string startupFile{get{return SettingFile("startup.json");}}
 static string ReadLogin(){
  using(var key=Registry.CurrentUser.OpenSubKey(RunKey))
   return key==null?null:key.GetValue(RunEntry) as string;
 }
 static bool OwnLogin(string value){return String.Equals(value,LoginCommand,StringComparison.OrdinalIgnoreCase);}
 static void ChangeLogin(bool enable){
  using(var key=Registry.CurrentUser.CreateSubKey(RunKey)){
   var current=key.GetValue(RunEntry);
   if(current!=null&&!OwnLogin(current as string))throw new IOException("已有其他版本的启动项，未覆盖或删除。");
   if(enable)key.SetValue(RunEntry,LoginCommand,RegistryValueKind.String);
   else key.DeleteValue(RunEntry,false);
  }
 }
 void BindStartup(UserControl page,Action<string> savedNotice,Action<string> error){
  Func<string,CheckBox> get=k=>(CheckBox)page.FindName(k);
  var login=get("LoginStart");
  bool changing=false;
  try{login.IsChecked=OwnLogin(ReadLogin());}
  catch(Exception ex){login.IsEnabled=false;error(ex.Message);}
  RoutedEventHandler loginChanged=(s,e)=>{
   if(changing)return;
   try{
    ChangeLogin(login.IsChecked==true);
    savedNotice(login.IsChecked==true?"已启用当前用户登录时启动。":"已关闭当前用户登录时启动。");
   }catch(Exception ex){changing=true;login.IsChecked=login.IsChecked!=true;changing=false;error(ex.Message);}
  };
  login.Checked+=loginChanged;login.Unchecked+=loginChanged;
  Action sync=()=>{
   changing=true;
   get("TrayEnabled").IsChecked=startup.Tray;
   get("HideOnClose").IsChecked=startup.CloseToTray;
   get("HideOnMinimize").IsChecked=startup.MinimizeToTray;
   get("StartHidden").IsChecked=startup.StartHidden;
   get("AutoModel").IsChecked=startup.AutoModel;
   get("HideOnClose").IsEnabled=get("HideOnMinimize").IsEnabled=get("StartHidden").IsEnabled=startup.Tray;
   changing=false;
  };
  sync();
  RoutedEventHandler change=(s,e)=>{
   if(changing)return;
   var old=startup;
   try{
    startup=new StartupOptions{Tray=get("TrayEnabled").IsChecked==true,
     CloseToTray=get("HideOnClose").IsChecked==true,MinimizeToTray=get("HideOnMinimize").IsChecked==true,
     StartHidden=get("StartHidden").IsChecked==true,AutoModel=get("AutoModel").IsChecked==true};
    ApplyTray();SaveResourceFile(startupFile,startup);
    savedNotice("启动与托盘设置已保存。");
   }catch(Exception ex){startup=old;ApplyTray();error(ex.Message);}
   sync();
  };
  foreach(string k in new[]{"TrayEnabled","HideOnClose","HideOnMinimize","StartHidden","AutoModel"}){
   var box=get(k);box.Checked+=change;box.Unchecked+=change;
  }
 }
 [System.Runtime.InteropServices.DllImport("user32.dll")]
 static extern bool DestroyIcon(IntPtr icon);
 static Drawing.Icon MakeTrayIcon(){
  using(var bmp=new Drawing.Bitmap(32,32))
  using(var g=Drawing.Graphics.FromImage(bmp))
  using(var bg=new Drawing.SolidBrush(Drawing.Color.FromArgb(8,119,101)))
  using(var pen=new Drawing.Pen(Drawing.Color.White,2.4f)){
   g.SmoothingMode=Drawing.Drawing2D.SmoothingMode.AntiAlias;
   g.FillEllipse(bg,0,0,32,32);
   g.DrawPolygon(pen,new[]{new Drawing.Point(16,5),new Drawing.Point(25,10),new Drawing.Point(25,21),new Drawing.Point(16,27),new Drawing.Point(7,21),new Drawing.Point(7,10)});
   g.DrawLines(pen,new[]{new Drawing.Point(7,10),new Drawing.Point(16,16),new Drawing.Point(25,10)});
   g.DrawLine(pen,16,16,16,27);
   var handle=bmp.GetHicon();
   try{using(var icon=Drawing.Icon.FromHandle(handle))return (Drawing.Icon)icon.Clone();}
   finally{DestroyIcon(handle);}
  }
 }
 void RestoreManager(){
  if(shutdown)return;
  if(!w.IsVisible)w.Show();
  if(w.WindowState==WindowState.Minimized)w.WindowState=restoreState;
  w.Activate();
 }
 bool HasTray{get{return trayIcon!=null&&trayIcon.Visible;}}
 void TrayPage(string name){RestoreManager();if(!busy)Navigate(name);}
 void ApplyTray(){
  if(!startup.Tray){if(trayIcon!=null)trayIcon.Visible=false;return;}
  if(trayIcon==null){
   iconImage=MakeTrayIcon();
   trayMenu=new Forms.ContextMenuStrip();
   trayMenu.Items.Add("打开管理器",null,(s,e)=>RestoreManager());
   var chat=trayMenu.Items.Add("打开聊天",null,(s,e)=>TrayPage("ChatRoom"));
   var monitor=trayMenu.Items.Add("性能监控",null,(s,e)=>TrayPage("Monitor"));
   trayMenu.Items.Add(new Forms.ToolStripSeparator());
   bool stopTarget=false;var service=trayMenu.Items.Add("启动模型",null,(s,e)=>{if(!busy&&!checking&&running==stopTarget)Run(stopTarget);});
   trayMenu.Items.Add(new Forms.ToolStripSeparator());
   var quit=trayMenu.Items.Add("退出管理器（保留模型服务）",null,(s,e)=>{
    RestoreManager();exiting=true;try{w.Close();}finally{exiting=false;}
   });
   trayMenu.Opening+=(s,e)=>{
    stopTarget=running;service.Text=running?"停止模型":"启动模型";
    service.Enabled=!busy&&!checking;
    quit.Enabled=chat.Enabled=monitor.Enabled=!busy;
   };
   trayIcon=new Forms.NotifyIcon{Icon=iconImage,Text="本地模型管理器",ContextMenuStrip=trayMenu};
   trayIcon.MouseClick+=(s,e)=>{if(e.Button==Forms.MouseButtons.Left)RestoreManager();};
  }
  trayIcon.Visible=true;
 }
 void SetupStartup(){
  try{if(File.Exists(startupFile))startup=json.Deserialize<StartupOptions>(File.ReadAllText(startupFile))??new StartupOptions();}
  catch(Exception ex){Record("设置",ex.Message,true);}
  try{ApplyTray();}catch(Exception ex){startup.Tray=false;Record("托盘",ex.Message,true);}
  wake=new EventWaitHandle(false,EventResetMode.AutoReset,WakeName);
  watcher=ThreadPool.RegisterWaitForSingleObject(wake,(state,timeout)=>{
   if(!w.Dispatcher.HasShutdownStarted)w.Dispatcher.BeginInvoke(new Action(RestoreManager));
  },null,Timeout.Infinite,false);
  w.StateChanged+=(s,e)=>{
   if(w.WindowState!=WindowState.Minimized)restoreState=w.WindowState;
   else if(startup.MinimizeToTray&&HasTray)w.Hide();
  };
  Application.Current.SessionEnding+=(s,e)=>exiting=true;
  w.Closing+=(s,e)=>{
   if(!exiting&&HasTray&&startup.CloseToTray){e.Cancel=true;w.Hide();}
  };
  w.Closed+=(s,e)=>{
   shutdown=true;watcher.Unregister(null);wake.Dispose();
   if(trayIcon!=null){trayIcon.Visible=false;trayIcon.Dispose();}
   if(trayMenu!=null)trayMenu.Dispose();
   if(iconImage!=null)iconImage.Dispose();
  };
 }
 async void OnManagerLoaded(object sender,RoutedEventArgs args){
  if(started)return;
  started=true;
  if(startup.StartHidden&&HasTray)w.Hide();
  await Refresh(true);
  if(shutdown)return;
  timer.Start();RefreshEstimate();CheckManager(false,false);
  if(!startup.AutoModel||running||busy)return;
  if(Text("State").Text!="已停止"||prefsText==null||!SameOptions(Current(),saved)){
   const string note="自动启动已跳过，请在启动台确认服务状态和保存的模型配置。";
   Record("服务",note,true);Message(note,true);RestoreManager();return;
  }
  Run(false);
 }
}

