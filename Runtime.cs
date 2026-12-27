using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Markup;
using System.Web.Script.Serialization;
using System.Collections.Generic;
using Map=System.Collections.Generic.Dictionary<string,object>;

partial class Picker {
 static readonly string[] RuntimeModes={"weekly","latest","stable","manual"};
 static readonly string[] McpModes={"daily","weekly","manual"};
 string RuntimeMode{get{return ReadPolicy("runtime-policy.json",RuntimeModes);}}
 string ReadPolicy(string filename,string[] modes){
  try{
   var mode=json.Deserialize<string>(File.ReadAllText(SettingFile(filename)));
   if(modes.Contains(mode))return mode;
  }catch(IOException){}catch(ArgumentException){}catch(InvalidOperationException){}catch(UnauthorizedAccessException){}
  return modes[0];
 }
 void BindUpdatePolicies(UserControl view,Action<string> saved,Action<string> error){
  BindPolicy(view,"Runtime","runtime-policy.json",RuntimeModes,new[]{
   "首次进入运行环境时检查，成功后 7 天内复用结果。可随时手动检查，包含预发布版。",
   "每天首次进入运行环境时检查最新构建，包含预发布版。",
   "每天首次进入运行环境时查询最新正式版，手动检查也会排除预发布版。",
   "进入运行环境时仅查看本地版本。点击「检查更新」查询最新构建，包含预发布版。"},
   "运行环境更新策略已保存，下次进入运行环境时生效。",saved,error);
  BindPolicy(view,"Mcp","mcp-policy.json",McpModes,new[]{
   "每天首次进入「已安装」时检查更新，当天再次打开会复用结果。",
   "进入「已安装」时，如果距上次检查已满 7 天或没有记录，就检查更新。",
   "进入「已安装」时只读取本地信息。点击「检查更新」时才联网查询。"},
   "MCP 更新策略已保存，下次进入「已安装」时生效。",saved,error);
 }
 void BindPolicy(UserControl view,string prefix,string file,string[] modes,string[] tips,string notice,Action<string> saved,Action<string> error){
  var combo=(ComboBox)view.FindName(prefix+"Policy");
  var hint=(TextBlock)view.FindName(prefix+"Hint");
  int last=Array.IndexOf(modes,ReadPolicy(file,modes));
  combo.SelectedIndex=last;hint.Text=tips[last];
  combo.SelectionChanged+=(s,e)=>{
   int next=combo.SelectedIndex;
   if(next<0||next==last)return;
   try{
    SaveResourceFile(SettingFile(file),modes[next]);
    last=next;hint.Text=tips[next];saved(notice);
   }catch(Exception ex){combo.SelectedIndex=last;error(ex.Message);}
  };
 }
 class EnvironmentView {
  class Package {
   public string name{get;set;}
   public long size{get;set;}
   public string sha{get;set;}
  }
  class Choice {
   public string tag{get;set;}
   public string cuda{get;set;}
   public Package[] packages{get;set;}
   public string Label{get{return "llama.cpp  "+tag+"      /      CUDA "+cuda+"      ·      "+Format(packages.Sum(x=>x.size));}}
  }
  readonly Picker host;
  readonly UserControl view;
  readonly ComboBox choices;
  readonly ProgressBar bar;
  readonly JavaScriptSerializer codec=new JavaScriptSerializer();
  bool working,canRestore,aborted;
  string current,currentCuda;
  Process proc;
  T Find<T>(string id)where T:FrameworkElement{return (T)view.FindName(id);}
  TextBlock Text(string id){return Find<TextBlock>(id);}
  Button Button(string id){return Find<Button>(id);}
  Choice Target{get{return choices.SelectedItem as Choice;}}
  public EnvironmentView(Picker picker){
   host=picker;
   view=PageView("Runtime");
   choices=Find<ComboBox>("Choices");bar=Find<ProgressBar>("Meter");
   choices.SelectionChanged+=(s,e)=>Controls();
   Button("Check").Click+=(s,e)=>Operate("check");
   Button("Install").Click+=(s,e)=>Operate("prepare");
   Button("Restore").Click+=(s,e)=>Operate("restore");
   Button("Storage").Click+=(s,e)=>{
    try{var dir=Path.Combine(host.ModelsRoot,"runtime");Directory.CreateDirectory(dir);Process.Start("explorer.exe","\""+dir+"\"");}
    catch(Exception ex){Notify(ex.Message,true);}
   };
   Button("Cancel").Click+=(s,e)=>{
    aborted=true;Button("Cancel").IsEnabled=false;Notify("正在取消，请稍候…");
    try{proc.StandardInput.WriteLine("cancel");proc.StandardInput.Flush();}catch{}
   };
   Button("Decline").Click+=(s,e)=>{if(answer!=null)answer.TrySetResult(false);};
   Button("Proceed").Click+=(s,e)=>{if(answer!=null)answer.TrySetResult(true);};
  }
  TaskCompletionSource<bool> answer;
  public UserControl Open(){
   if(host.currentPage!="Runtime")Operate("open");
   return view;
  }
  async Task<bool> ConfirmSwitch(){
   answer=new TaskCompletionSource<bool>();
   var prompt=Find<Border>("Prompt");
   prompt.Visibility=Visibility.Visible;
   Button("Decline").Focus();
   try{return await answer.Task;}
   finally{prompt.Visibility=Visibility.Collapsed;answer=null;}
  }
  void Notify(string text,bool error=false){if(error||text.StartsWith("运行环境已就绪"))host.Record("运行环境",text,error);Text("Status").Text=text;Text("Status").Foreground=Ink(error?"#A53227":"#435D74");}
  void Controls(){
   var t=Target;
   Button("Check").IsEnabled=!working;
   choices.IsEnabled=!working&&choices.Items.Count>0;
   Button("Restore").IsEnabled=!working&&canRestore;
   Button("Install").IsEnabled=!working&&t!=null;
   Button("Install").Content=t!=null&&t.tag==current&&t.cuda==currentCuda?"重新安装":"安装 / 更新";
   Text("Description").Text=t==null?"仅列出引擎与 CUDA 运行库齐全的官方构建。检查更新不会自动安装。":
    "引擎 "+Format(t.packages[0].size)+"    ·    CUDA "+Format(t.packages[1].size)+"    ·    校验 SHA-256，复用已缓存的安装包。";
  }
  async Task<Map> Command(string action,Choice target=null,string mode=null,bool automatic=false){
   var request=new Map{{"action",action},{"sources",host.sources}};
   if(action=="check"){request["mode"]=mode;request["automatic"]=automatic;}
   if(action=="prepare"){request["folder"]=host.ModelsRoot;request["history"]=host.destinations.ToArray();}
   if(target!=null){request["tag"]=target.tag;request["cuda"]=target.cuda;request["hashes"]=target.packages.Select(x=>x.sha).ToArray();}
   var script=Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"runtime.py");
   var si=new ProcessStartInfo("python.exe","-I -u \""+script+"\""){WorkingDirectory=host.root,UseShellExecute=false,CreateNoWindow=true,RedirectStandardInput=true,RedirectStandardOutput=true,RedirectStandardError=true};
   bar.IsIndeterminate=true;
   using(var p=Process.Start(si)){
    proc=p;Button("Cancel").IsEnabled=action=="prepare";
    try{
     var error=p.StandardError.ReadToEndAsync();
     var bytes=utf.GetBytes(codec.Serialize(request)+"\n");
     p.StandardInput.BaseStream.Write(bytes,0,bytes.Length);p.StandardInput.BaseStream.Flush();
     string line;Map result=null;
     while((line=await p.StandardOutput.ReadLineAsync())!=null){
      var data=codec.Deserialize<Map>(line);var kind=(string)data["kind"];
      if(kind=="error")throw new Exception((string)data["text"]);
      if(kind=="progress"&&!aborted){
       bar.IsIndeterminate=false;bar.Value=Convert.ToDouble(data["percent"]);Notify((string)data["text"]);
      }
      if(kind=="complete")result=(Map)data["result"];
     }
     var log=await error;
     if(result==null)throw new Exception("操作未完成。"+log.Substring(0,Math.Min(log.Length,160)));
     return result;
    }finally{proc=null;Button("Cancel").IsEnabled=false;bar.IsIndeterminate=false;}
   }
  }
  async Task Inspect(){
   var data=await Command("inspect");
   var now=(Map)data["current"];var prev=data["previous"] as Map;
   current=Text("Engine").Text=(string)now["tag"];currentCuda=Text("Cuda").Text=(string)now["cuda"];
   canRestore=prev!=null;
   Text("Previous").Text=canRestore?"可回滚至 "+prev["tag"]+"  /  CUDA "+prev["cuda"]:"首次更换已有环境后，将保留上一版供回滚。";
  }
  async Task Activate(bool restore){
   var old=await Task.Run(()=>host.Existing());
   if(old!=null){
    if(!await ConfirmSwitch())throw new Exception("已取消切换，原服务保持运行。");
   }
   bool stopped=false,switched=false;Exception failure=null;
   try{
    if(old!=null){Notify("正在停止当前服务…");await Task.Run(()=>host.Stop(old.Process));stopped=true;}
    Notify("正在验证并切换运行环境…");
    await Command(restore?"restore":"activate");switched=true;
    if(stopped){
     Notify("正在重新加载原来的模型并验证服务…");
     await Task.Run(()=>host.Start(old.Arguments,host.active.Keys.ToArray(),host.FromProcess(old)));
    }
   }catch(Exception ex){failure=ex;}
   if(failure!=null){
    if(stopped){
     Notify("正在恢复先前环境…");
     if(switched)await Command("restore");
     await Task.Run(()=>host.Start(old.Arguments,host.active.Keys.ToArray(),host.FromProcess(old)));
    }
    throw failure;
   }

  }
  async void Operate(string action){
   if(working||host.busy)return;
   bool installing=action=="prepare"||action=="restore";
   if(installing)host.Lock(true);
   working=true;aborted=false;bar.Value=0;Controls();Button("Cancel").IsEnabled=false;
   try{
    if(action=="check"||action=="open"){
     var mode=host.RuntimeMode;
     bool automatic=action=="open";
     choices.ItemsSource=null;
     Notify("正在检测安装状态…");
     await Inspect();
     if(automatic&&mode=="manual"){Notify("已启用手动检查。点击「检查更新」获取安装版本。");return;}
     Notify(automatic?"正在读取版本信息…":"正在检查可用版本…");
     var data=await Command("check",null,mode,automatic);
     if(mode!=host.RuntimeMode){Notify("更新策略已改变，请重新检查。");return;}
     var rows=codec.ConvertToType<List<Choice>>(data["choices"]);
     if(rows.Count==0)throw new Exception(mode=="stable"?"最新正式版没有匹配的 Windows CUDA 安装包。":"没有找到可校验的 Windows CUDA 配套包。");
     choices.ItemsSource=rows;
     choices.SelectedItem=rows.FirstOrDefault(x=>x.cuda==currentCuda)??rows[0];
     string note=(string)data["note"];
     int local,remote;
     if(current.StartsWith("b")&&int.TryParse(current.Substring(1),out local)&&int.TryParse(Target.tag.Substring(1),out remote)&&remote<local){
      Notify(note+"所选构建早于本地版本，安装将降级。");return;
     }
     Notify(note+(Target.tag==current&&Target.cuda==currentCuda?"当前版本与推荐项一致。":"默认优先沿用当前 CUDA 分支。"));
    }else{
     if(action=="prepare"){
      Notify("正在获取官方安装包…");await Command("prepare",Target);
      if(aborted)throw new Exception("已取消，未切换运行环境。");
     }
     await Activate(action=="restore");await Inspect();bar.Value=100;
     Notify("运行环境已就绪。已验证引擎启动及 CUDA 设备识别。");
    }
   }catch(Exception ex){Notify(ex.GetBaseException().Message,true);}
   finally{working=false;Controls();if(installing)host.Lock(false);}
  }
 }
}
