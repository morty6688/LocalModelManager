using System;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.Wpf;

partial class Picker {
 UserControl chatPage;
 Window chatWindow;
 Action restoreLayout;
 void RestoreLayout(){
  if(restoreLayout==null)return;
  var restore=restoreLayout;restoreLayout=null;restore();
 }
 static class ChatSnap {
  [StructLayout(LayoutKind.Sequential)]
  internal struct Box {public int Left,Top,Right,Bottom;}
  // INPUT contains a pointer-aligned union. The project targets x64.
  [StructLayout(LayoutKind.Explicit,Size=40)]
  struct Input {
   [FieldOffset(0)] public uint type;
   [FieldOffset(8)] public ushort key;
   [FieldOffset(12)] public uint flags;
  }
  [DllImport("user32.dll")] static extern IntPtr GetForegroundWindow();
  [DllImport("user32.dll")] static extern short GetAsyncKeyState(int key);
  [DllImport("user32.dll")] static extern uint SendInput(uint count,Input[] inputs,int size);
  [DllImport("user32.dll")] static extern bool IsWindowArranged(IntPtr hwnd);
  [DllImport("user32.dll")] static extern bool GetWindowRect(IntPtr hwnd,out Box rect);
  [DllImport("user32.dll")] static extern bool SetWindowPos(IntPtr hwnd,IntPtr after,int x,int y,int width,int height,uint flags);
  [DllImport("dwmapi.dll")] static extern int DwmGetWindowAttribute(IntPtr hwnd,int attr,out Box rect,int size);
  [StructLayout(LayoutKind.Sequential)]
  struct Placement {
   public int size,flags,show,minX,minY,maxX,maxY;
   public Box bounds;
  }
  [DllImport("user32.dll")] static extern bool GetWindowPlacement(IntPtr hwnd,ref Placement placement);
  [DllImport("user32.dll")] static extern bool SetWindowPlacement(IntPtr hwnd,ref Placement placement);
  internal static void ClearSnap(IntPtr hwnd){
   // Updating WPF bounds alone leaves Windows treating the restored window as snapped.
   var p=new Placement{size=Marshal.SizeOf(typeof(Placement))};
   if(Arranged(hwnd)&&GetWindowPlacement(hwnd,ref p))SetWindowPlacement(hwnd,ref p);
  }
  internal static IntPtr Handle(Window window){return new System.Windows.Interop.WindowInteropHelper(window).Handle;}
  internal static bool Arranged(IntPtr hwnd){
   try{return IsWindowArranged(hwnd);}catch(EntryPointNotFoundException){return false;}
  }
  internal static bool Snap(IntPtr hwnd,ushort arrow){
   if(hwnd==IntPtr.Zero||Arranged(hwnd)||IntPtr.Size!=8)return false;
   foreach(int key in new[]{16,17,18,91,92,37,39})if(GetAsyncKeyState(key)<0)return false;
   var keys=new[]{new Input{type=1,key=91},new Input{type=1,key=arrow},
    new Input{type=1,key=arrow,flags=2},new Input{type=1,key=91,flags=2}};
   return GetForegroundWindow()==hwnd&&SendInput(4,keys,40)==4;
  }
  internal static void Fit(IntPtr hwnd,System.Drawing.Rectangle area){
   Box raw,visible;
   if(!GetWindowRect(hwnd,out raw))return;
   if(DwmGetWindowAttribute(hwnd,9,out visible,16)!=0)visible=raw;
   int left=visible.Left-raw.Left,top=visible.Top-raw.Top;
   SetWindowPos(hwnd,IntPtr.Zero,area.Left-left,area.Top-top,
    area.Width+left+raw.Right-visible.Right,area.Height+top+raw.Bottom-visible.Bottom,0x14);
  }
 }
 async void TileWithChat(Window popup){
  var main=ChatSnap.Handle(w);
  var area=System.Windows.Forms.Screen.FromHandle(main).WorkingArea;
  var scale=PresentationSource.FromVisual(w).CompositionTarget.TransformToDevice;
  if(area.Width/scale.M11<1200||area.Height/scale.M22<620){popup.Show();return;}
  var bounds=w.RestoreBounds;
  var state=w.WindowState;
  double minimum=w.MinWidth;
  Action restore=()=>{
   w.WindowState=WindowState.Normal;ChatSnap.ClearSnap(main);w.MinWidth=minimum;
   w.Left=bounds.Left;w.Top=bounds.Top;w.Width=bounds.Width;w.Height=bounds.Height;
   w.WindowState=state;
  };
  restoreLayout=restore;
  Func<bool> active=()=>restoreLayout==restore&&chatWindow==popup&&!chatClosing;
  try{
   w.WindowState=WindowState.Normal;ChatSnap.ClearSnap(main);w.MinWidth=600;
   popup.WindowStartupLocation=WindowStartupLocation.Manual;
   popup.Width=area.Width/scale.M11/2;popup.Height=area.Height/scale.M22;
   popup.Left=area.Left/scale.M11+popup.Width;popup.Top=area.Top/scale.M22;
   popup.ShowActivated=false;popup.Show();
   var chat=ChatSnap.Handle(popup);
   if(ChatSnap.Snap(main,0x25)){
    await Task.Delay(260);
    if(!active())return;
    if(ChatSnap.Arranged(main)&&popup.Activate()&&ChatSnap.Snap(chat,0x27)){
     await Task.Delay(300);
     if(!active()||ChatSnap.Arranged(chat)&&ChatSnap.Arranged(main))return;
    }
   }
   if(!active())return;
   var left=area;left.Width=area.Width/2;
   var right=area;right.X=left.Right;right.Width=area.Right-left.Right;
   ChatSnap.ClearSnap(main);ChatSnap.ClearSnap(chat);
   ChatSnap.Fit(main,left);ChatSnap.Fit(chat,right);
   if(w.IsActive)popup.Activate();
  }catch(Exception ex){if(active()){popup.Close();ChatStatus(ex.Message);}}
 }

 void ToggleChatWindow(){
  if(chatWindow!=null){chatWindow.Close();return;}
  if(busy||chatClosing)return;
  var frame=UI<Grid>("Page");
  var button=ChatUI<Button>("DetachChat");
  var popup=new Window{Title="聊天 · 本地模型管理器",Width=Math.Min(980,SystemParameters.WorkArea.Width),
   Height=Math.Min(760,SystemParameters.WorkArea.Height),MinWidth=575,MinHeight=420,
   Background=w.Background,WindowStartupLocation=WindowStartupLocation.CenterScreen};
  // Move the same WebView2 control, including its live conversation and draft.
  popup.Resources.MergedDictionaries.Add(w.Resources);
  popup.Closing+=(s,e)=>{
   if(chatClosing)return;
   popup.Content=null;chatWindow=null;RestoreLayout();
   button.Content="拆出聊天";button.ToolTip="在独立窗口聊天，主窗口显示性能监控";
   chatPage.Visibility=Visibility.Collapsed;frame.Children.Add(chatPage);
   if(!busy)Navigate("ChatRoom");
  };
  frame.Children.Remove(chatPage);chatWindow=popup;
  button.Content="放回主窗口";button.ToolTip="关闭独立窗口并将聊天放回主窗口";
  try{
   popup.Content=chatPage;Navigate("Monitor");TileWithChat(popup);
  }catch(Exception ex){popup.Close();ChatStatus(ex.Message);}
 }
 WebView2 chatView;
 bool chatReady,chatReleased,chatClosing,chatWaiting;
 int chatPid;
 Process chatProcess;
 T ChatUI<T>(string key) where T:FrameworkElement{return (T)chatPage.FindName(key);}
 void ChatStatus(string text){
  var label=ChatUI<TextBlock>("ChatStatus");label.Text=text;label.ToolTip=text;
 }
 UserControl ChatPage(){
  if(chatPage!=null)return chatPage;
  chatPage=PageView("ChatPage");BindMode(ChatUI<ComboBox>("ChatMode"));
  ChatUI<Button>("DetachChat").Click+=(s,e)=>ToggleChatWindow();
  ChatUI<Button>("SessionList").Click+=(s,e)=>SessionShortcut("b");
  ChatUI<Button>("NewSession").Click+=(s,e)=>SessionShortcut("O");
  ChatUI<Button>("FindSession").Click+=(s,e)=>SessionShortcut("k");
  ChatUI<Button>("ExternalChat").Click+=(s,e)=>{
   try{if(chatReady)Process.Start(new ProcessStartInfo(url){UseShellExecute=true});}
   catch(Exception ex){ChatStatus(ex.Message);}
  };
  ChatUI<Button>("RefreshChat").Click+=(s,e)=>{
   try{if(chatView!=null&&chatView.CoreWebView2!=null)chatView.CoreWebView2.Reload();}
   catch(Exception ex){ChatError(ex.Message);}
  };
  ChatUI<Button>("ReleaseChat").Click+=(s,e)=>{
   chatReleased=true;DisposeChat();ChatPlaceholder("聊天页已释放","模型服务仍在运行。重新打开会使用内置聊天的本地记录。");
  };
  ChatUI<Button>("ChatAction").Click+=(s,e)=>{
   if(!running){Navigate("Home");return;}
   chatReleased=false;SyncChat(chatReady);
  };
  w.Closed+=(s,e)=>{chatClosing=true;DisposeChat();if(chatWindow!=null)chatWindow.Close();};
  return chatPage;
 }
 // The app owns its conversations. Route commands through its shortcut handler,
 // without reading messages or writing to its IndexedDB schema.
 async void SessionShortcut(string key){
  var view=chatView;
  try{
   if(view==null||view.CoreWebView2==null||!ChatOrigin(view.CoreWebView2.Source))return;
   view.Focus();
   string script=@"(()=>{
     if(location.origin!=='http://127.0.0.1:18080')return false;
     const key='"+key+@"';
     const event=new KeyboardEvent('keydown',{key,code:'Key'+key.toUpperCase(),ctrlKey:true,shiftKey:key==='O',bubbles:true,cancelable:true});
     return !document.dispatchEvent(event);
    })()";
   string handled=await view.CoreWebView2.ExecuteScriptAsync(script);
   if(view!=chatView)return;
   ChatStatus(handled=="true"?ChatLabel():"请使用聊天页左上角的原生导航");
  }catch(Exception){if(view==chatView)ChatStatus("请等待页面就绪后重试");}
 }
 void ChatPlaceholder(string title,string note){
  ChatUI<StackPanel>("SessionActions").IsEnabled=false;
  ChatUI<Grid>("ChatHost").Visibility=Visibility.Collapsed;
  ChatUI<StackPanel>("ChatEmpty").Visibility=Visibility.Visible;
  ChatUI<TextBlock>("ChatTitle").Text=title;
  ChatUI<TextBlock>("ChatNote").Text=note;
  var action=ChatUI<Button>("ChatAction");
  action.Content=running?"打开内置聊天":"前往启动台";
  action.IsEnabled=!running||chatReady;
  ChatUI<Button>("RefreshChat").IsEnabled=ChatUI<Button>("ReleaseChat").IsEnabled=false;
  ChatStatus(title);
 }
 void DisposeChat(){
  var previous=chatView;chatView=null;
  if(previous==null)return;
  ChatUI<Grid>("ChatHost").Children.Clear();
  previous.Dispose();
 }
 async Task PrepareChatMove(){
  if(chatView!=null)throw new IOException("请先在聊天页点击「释放聊天页」，再迁移目录。");
  var process=chatProcess;
  if(process!=null&&!process.HasExited&&!await Task.Run(()=>process.WaitForExit(6000)))
   throw new IOException("聊天数据仍在写入，请稍后再迁移。");
 }
 void ChatError(string reason){
  chatReleased=true;DisposeChat();
  ChatPlaceholder("无法打开内置聊天",reason+" 可重试或使用「浏览器打开」。");
  Record("服务","内置聊天："+reason,true);
 }
 string ChatLabel(){
  return runningOptions==null||runningOptions.Context<=0?"本地服务":Short(runningOptions.FileName)+"  ·  "+Length(runningOptions.Context);
 }
 void SyncChat(bool ready){
  // A busy server can miss a health poll without exiting. Keep the document and draft.
  if(running&&chatPid==pid&&chatView!=null&&chatReady&&!ready){
   chatWaiting=true;ChatStatus("等待服务响应…");return;
  }
  if(chatWaiting&&ready&&chatView!=null)ChatStatus(ChatLabel());
  chatWaiting=false;
  bool changed=chatReady!=ready||chatPid!=pid;
  chatReady=ready;chatPid=pid;
  if(changed&&ready&&!chatClosing)TrackResources();
  if(chatPage==null||chatClosing)return;
  ChatUI<Button>("ExternalChat").IsEnabled=ready;
  if(changed){DisposeChat();chatReleased=false;}
  if(!ready){
   ChatPlaceholder(running?"正在等待模型就绪":"模型服务未启动",running?"服务就绪后将自动打开聊天。":"请先在启动台选择模型并启动服务。内置聊天无需打开 Chrome。");
  }else if((currentPage=="ChatRoom"||chatWindow!=null)&&chatView==null&&!chatReleased)LoadChat();
 }
 static bool ChatOrigin(string address){
  Uri uri;
  return Uri.TryCreate(address,UriKind.Absolute,out uri)&&uri.Scheme=="http"&&uri.Host=="127.0.0.1"&&uri.Port==18080&&uri.UserInfo=="";
 }
 async void LoadChat(){
  ChatPlaceholder("正在打开聊天","正在加载本地页面…");
  ChatUI<Button>("ChatAction").IsEnabled=false;
  WebView2 view=null;
  try{
   view=new WebView2();
   chatView=view;
   view.CreationProperties=new CoreWebView2CreationProperties{UserDataFolder=Absolute(@"data\chat")};
   var slot=ChatUI<Grid>("ChatHost");
   slot.Children.Add(view);slot.Visibility=Visibility.Visible;
   await view.EnsureCoreWebView2Async();
   if(chatView!=view||chatClosing)return;
   var core=view.CoreWebView2;
   if(chatProcess!=null)chatProcess.Dispose();
   chatProcess=Process.GetProcessById((int)core.BrowserProcessId);
   core.Settings.AreHostObjectsAllowed=false;
   core.Settings.IsWebMessageEnabled=true;
   core.WebMessageReceived+=(s,e)=>{
    if(view==chatView&&ChatOrigin(e.Source))ReportToolCounts(e.WebMessageAsJson);
   };
   await core.AddScriptToExecuteOnDocumentCreatedAsync(RouterScript());
   if(view!=chatView||chatClosing)return;
   core.Settings.AreDevToolsEnabled=false;
   core.Settings.IsPasswordAutosaveEnabled=false;
   core.Settings.IsGeneralAutofillEnabled=false;
   core.PermissionRequested+=(s,e)=>{e.State=CoreWebView2PermissionState.Deny;};
   core.NewWindowRequested+=(s,e)=>{
    e.Handled=true;
    if(chatView==view)ChatStatus("已拦截新窗口，可复制链接到浏览器打开");
   };
   core.NavigationStarting+=(s,e)=>{
    if(!ChatOrigin(e.Uri)||view!=chatView){e.Cancel=true;return;}
    ChatUI<StackPanel>("SessionActions").IsEnabled=false;
    ChatStatus("正在加载本地聊天…");
   };
   core.NavigationCompleted+=async(s,e)=>{
    if(chatView!=view||chatClosing)return;
    if(!e.IsSuccess&&e.WebErrorStatus!=CoreWebView2WebErrorStatus.OperationCanceled){
     string reason=e.WebErrorStatus.ToString();
     await w.Dispatcher.InvokeAsync(new Action(()=>{if(chatView==view)ChatError(reason);}));
     return;
    }
    ChatUI<StackPanel>("SessionActions").IsEnabled=true;
    ChatStatus(ChatLabel());
    await SetChatMode();
   };
   core.ProcessFailed+=(s,e)=>{
    if(e.ProcessFailedKind==CoreWebView2ProcessFailedKind.BrowserProcessExited||e.ProcessFailedKind==CoreWebView2ProcessFailedKind.RenderProcessExited)
     w.Dispatcher.BeginInvoke(new Action(()=>{if(chatView==view)ChatError("页面进程已退出。");}));
   };
   // Keep the embedded sidebar independent of Llama Chat's desktop minimum.
   await core.AddScriptToExecuteOnDocumentCreatedAsync(@"(()=>{
    if(window.top!==window||location.origin!=='http://127.0.0.1:18080')return;
    const desktop=matchMedia('(min-width:768px)'),key='LocalModelManager.sessionWidth';
    const handle='[data-slot=sidebar-resize-handle]';
    const drawerId='local-session-grip';
    const grips=handle+',#'+drawerId;
    let width=200;
    try{
     if(desktop.matches&&localStorage.getItem('LlamaUi.sidebarExpanded')===null)localStorage.setItem('LlamaUi.sidebarExpanded','true');
     width=Number(localStorage.getItem(key))||200;
    }catch{}
    function init(){
     const root=document.documentElement,style=document.createElement('style');
     style.textContent='@media(min-width:768px){:root{--sidebar-width:min(var(--session-size),calc(100vw - 420px))!important;--sidebar-min-width:160px!important}aside.is-expanded:has('+handle+'){--sidebar-fade:1!important;--sidebar-min-width:160px!important}aside.is-expanded:has('+handle+')>div:first-child{--sidebar-min-width:160px!important}html[data-drag-session] aside.is-expanded{transition:none!important;user-select:none}}';
     // Mobile Llama Chat uses --sidebar-reveal for both the drawer and the
     // content translation. It does not render its desktop resize grip.
     style.textContent+=`
      @media (forced-colors: none){
       :root{--lmm-rail:#48677382;--lmm-hover:#22736eb1;--lmm-drag:#087765}
       :root.dark,.dark,[data-theme=dark]{--lmm-rail:#9ec5c566;--lmm-hover:#91c5c1aa;--lmm-drag:#50ddc3}
       html,body,body *:not(.scrollbar-none):not(.no-scrollbar){scrollbar-color:auto!important}
       *::-webkit-scrollbar{width:12px!important;height:12px!important}
       *::-webkit-scrollbar-button{display:none!important}
       *::-webkit-scrollbar-track,*::-webkit-scrollbar-corner{background:transparent!important}
       *::-webkit-scrollbar-thumb{border:4px solid transparent!important;border-radius:12px!important;background:transparent!important;background-clip:padding-box!important}
       html:hover::-webkit-scrollbar-thumb,body:hover::-webkit-scrollbar-thumb,body *:hover::-webkit-scrollbar-thumb{background-color:var(--lmm-rail)!important}
       *::-webkit-scrollbar-thumb:hover{background-color:var(--lmm-hover)!important}
       *::-webkit-scrollbar-thumb:active{background-color:var(--lmm-drag)!important}
      }
      #local-session-grip{display:none}
      @media(max-width:767.98px){
       :root{--sidebar-reveal:min(var(--session-size),80vw)!important}
       body:has(aside.is-expanded:not([inert])) #local-session-grip{
        display:flex;position:fixed;z-index:40;top:12px;bottom:12px;
        left:calc(var(--sidebar-reveal) - 6px);width:12px;
        cursor:ew-resize;touch-action:none;user-select:none;align-items:center;justify-content:center
       }
       #local-session-grip::before{content:'';width:4px;height:40px;border-radius:4px;background:#82939d99}
       #local-session-grip:hover::before,html[data-drag-session] #local-session-grip::before{background:#09977f}
       html[data-drag-session] [style*='--sidebar-reveal']{transition:none!important}
      }`;
     document.head.append(style);
     const drawerGrip=document.createElement('div');
     drawerGrip.id=drawerId;
     drawerGrip.title='拖动调整会话栏宽度，双击恢复默认';
     document.body.append(drawerGrip);
     // When tiling narrows a desktop chat, close the mobile drawer once.
     // Restore the prior desktop choice when the view grows again.
     let expandedBeforeTile=null;
     desktop.addEventListener('change',()=>requestAnimationFrame(()=>requestAnimationFrame(()=>{
      const expanded=!!document.querySelector('aside.is-expanded');
      if(!desktop.matches)expandedBeforeTile=expanded;
      const desired=desktop.matches?expandedBeforeTile:false;
      if(desktop.matches)expandedBeforeTile=null;
      if(desired!==null&&expanded!==desired)
       document.dispatchEvent(new KeyboardEvent('keydown',{key:'b',code:'KeyB',ctrlKey:true,bubbles:true,cancelable:true}));
     })));
     function set(value){
      width=Math.max(160,Math.min(512,Math.round(value)));
      root.style.setProperty('--session-size',width+'px');
     }
     function save(){try{localStorage.setItem(key,String(width))}catch{}}
     set(width);
     document.addEventListener('dblclick',e=>{
      if(!e.target.closest?.(grips))return;
      e.stopImmediatePropagation();e.preventDefault();set(200);save();
     },true);
     document.addEventListener('pointerdown',e=>{
      const grip=e.target.closest?.(grips);
      if(!grip||e.button!==0||!e.isPrimary)return;
      const aside=grip===drawerGrip?document.querySelector('aside.is-expanded'):grip.closest('aside');
      if(!aside)return;
      e.stopImmediatePropagation();e.preventDefault();
      const start=aside.getBoundingClientRect().width-e.clientX,old=width;
      grip.setPointerCapture(e.pointerId);
      root.dataset.dragSession='';
      const move=p=>{if(p.pointerId===e.pointerId)set(Math.min(desktop.matches?innerWidth-420:innerWidth*0.8,start+p.clientX))};
      function end(p){
       if(p.pointerId!==e.pointerId)return;
       delete root.dataset.dragSession;
       grip.removeEventListener('pointermove',move);
       for(const name of events)grip.removeEventListener(name,end);
       if(p.type==='pointerup')save();else set(old);
      }
      const events=['pointerup','pointercancel','lostpointercapture'];
      grip.addEventListener('pointermove',move);
      for(const name of events)grip.addEventListener(name,end);
     },true);
    }
    if(document.readyState==='loading')document.addEventListener('DOMContentLoaded',init,{once:true});else init();
   })()");
   if(chatView!=view||chatClosing)return;
   ChatUI<StackPanel>("ChatEmpty").Visibility=Visibility.Collapsed;
   ChatUI<Button>("RefreshChat").IsEnabled=ChatUI<Button>("ReleaseChat").IsEnabled=true;
   core.Navigate(url);
  }catch(Exception ex){if(chatView==view&&!chatClosing)ChatError(ex.GetBaseException().Message);}
 }
}


