using System;
using System.IO;
using System.Linq;
using System.Net;
using System.Collections.Generic;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Web.Script.Serialization;
using Map=System.Collections.Generic.Dictionary<string,object>;

partial class Picker {
 class ToolCosts {
  public string Model{get;set;}
  public Dictionary<string,int> Costs{get;set;}
  public int Overhead{get;set;}
 }
 ToolCosts costs;
 bool gettingCosts,settingMode;
 int costPid;
 string toolMode="auto";
 static readonly string[] modes={"auto","all","off"};
 string CostPath{get{return SettingFile("tool-costs.json");}}
 string ModePath{get{return SettingFile("tool-mode.txt");}}
 void BudgetInit(){
  try{
   if(File.Exists(CostPath))costs=json.Deserialize<ToolCosts>(File.ReadAllText(CostPath));
   if(costs!=null&&(costs.Costs==null||costs.Costs.Values.Any(v=>v<0||v>10000000)||costs.Overhead<0||costs.Overhead>100000))costs=null;
   if(File.Exists(ModePath)){
    string mode=File.ReadAllText(ModePath).Trim();if(modes.Contains(mode))toolMode=mode;
   }
  }catch(Exception){costs=null;}
  BindMode(UI<ComboBox>("ToolMode"));
 }
 void BindMode(ComboBox box){
  box.ItemsSource=new[]{"按需加载","全部工具","关闭工具"};
  box.SelectedIndex=Array.IndexOf(modes,toolMode);
  box.SelectionChanged+=async(s,e)=>{
   if(settingMode||box.SelectedIndex<0)return;
   settingMode=true;
   try{
    string next=modes[box.SelectedIndex];
    try{
     SaveToolFile(ModePath,next);toolMode=next;
    }catch(Exception ex){Message("工具模式未保存："+ex.Message,true);box.SelectedIndex=Array.IndexOf(modes,toolMode);return;}
    UI<ComboBox>("ToolMode").SelectedIndex=box.SelectedIndex;
    if(chatPage!=null)ChatUI<ComboBox>("ChatMode").SelectedIndex=box.SelectedIndex;
    DrawBudget();
   }finally{settingMode=false;}
   await SetChatMode();
  };
 }
 void SaveToolFile(string path,string text){
  if(File.Exists(path)){ReplaceConfig(path,text,null);return;}
  string tmp=path+"."+Guid.NewGuid().ToString("N");
  try{File.WriteAllText(tmp,text,utf);File.Move(tmp,path);}
  finally{if(File.Exists(tmp))File.Delete(tmp);}
 }
 async Task SetChatMode(){
  var view=chatView;
  if(view==null)return;
  try{
   if(view.CoreWebView2!=null&&ChatOrigin(view.CoreWebView2.Source))
    await view.CoreWebView2.ExecuteScriptAsync("window.setManagerToolMode?.('"+toolMode+"')");
   if(view==chatView)ChatUI<TextBlock>("RoundTools").Text=toolMode=="auto"?"按任务筛选工具，发送后显示开销":toolMode=="off"?"不附带工具定义":"发送页面已开启的全部工具，注意上下文上限";
  }catch(Exception){if(view==chatView)ChatStatus("工具模式更新失败，请刷新页面");}
 }
 void DrawBudget(){
  if(weights==null||context==null)return;
  int max=Tokens(context.Text);
  var text=Text("ToolBudget");var selected=Selected();
  int known=0;long total=0;
  foreach(var pair in checks){
   int value;
   bool measured=costs!=null&&costs.Costs.TryGetValue(pair.Key,out value);
   pair.Value.ToolTip=measured?"单独加载约 "+costs.Costs[pair.Key].ToString("N0")+" tokens":"首次加载后测量";
   if(measured&&pair.Value.IsChecked==true){total+=Math.Max(0,costs.Costs[pair.Key]-costs.Overhead);known++;}
  }
  if(known>0)total+=costs.Overhead;
  int missing=selected.Length-known;
  bool other=known>0&&!SamePath.Equals(Current().FileName,costs.Model);
  bool over=max>0&&total>=max;
  bool warn=over||missing>0||total>max*0.75;
  string amount=missing==selected.Length&&missing>0?"待测量":(missing>0?"已测 ":"约 ")+total.ToString("N0")+" / "+max.ToString("N0")+" tokens";
  string note=missing>0?missing+" 项待测":other?"跨模型参考":"";
  if(over)note="全量超限"+(note==""?"":" · "+note);
  if(toolMode=="auto")note+=(note==""?"":"，")+"按任务筛选";
  if(toolMode=="off")note="本轮不加载工具";
  text.Text="全部工具 "+amount+(note!=""?"  ·  "+note:"");
  text.Foreground=Ink(toolMode=="off"?"#53697D":warn?"#AC4C18":"#087765");
  text.ToolTip=text.Text+"\n估算仅含 MCP 定义，不含系统提示、聊天记录、浏览器工具和回复。\n悬停各项查看单独开销。内置聊天按需加载不会停止 MCP 进程。";
 }
 static string BudgetPost(string route,object body,JavaScriptSerializer codec){
  var req=(HttpWebRequest)WebRequest.Create(url+route);req.Proxy=null;req.Method="POST";
  req.Timeout=5000;req.ReadWriteTimeout=5000;req.AllowAutoRedirect=false;req.ContentType="application/json";
  byte[] b=utf.GetBytes(codec.Serialize(body));
  using(var stream=req.GetRequestStream())stream.Write(b,0,b.Length);
  using(var response=req.GetResponse())using(var r=new StreamReader(response.GetResponseStream()))return r.ReadToEnd();
 }
 ToolCosts MeasureTools(string model,ToolCosts previous){
  var codec=new JavaScriptSerializer{MaxJsonLength=16777216};
  var tools=codec.Deserialize<List<Map>>(Get("tools")).Where(t=>t.ContainsKey("mcp_server")&&t.ContainsKey("definition")).ToList();
  var result=new ToolCosts{Model=model,Costs=previous!=null&&SamePath.Equals(previous.Model,model)?new Dictionary<string,int>(previous.Costs):new Dictionary<string,int>()};
  if(tools.Count==0)return result;
  Func<object[],int> count=items=>{
   var body=new {messages=new[]{new {role="user",content="hello"}},tools=items};
   string prompt=(string)codec.Deserialize<Map>(BudgetPost("apply-template",body,codec))["prompt"];
   var raw=BudgetPost("tokenize",new {content=prompt,parse_special=true},codec);
   return ((System.Collections.ICollection)codec.Deserialize<Map>(raw)["tokens"]).Count;
  };
  int baseline=count(new object[0]),sum=0;
  var groups=tools.GroupBy(x=>(string)x["mcp_server"]).ToArray();
  foreach(var group in groups){
   int n=Math.Max(0,count(group.Select(x=>x["definition"]).ToArray())-baseline);
   result.Costs[group.Key]=n;sum+=n;
  }
  if(groups.Length>1){
   int combined=count(tools.Select(x=>x["definition"]).ToArray())-baseline;
   result.Overhead=Math.Max(0,(int)Math.Round((double)(sum-combined)/(groups.Length-1)));
  }
  return result;
 }
 async void MeasureWhenReady(){
  if(gettingCosts||pid==0||pid==costPid||runningOptions==null||active.Count==0)return;
  int id=pid;costPid=id;gettingCosts=true;
  string model=runningOptions.FileName;
  try{
   var prior=costs;
   var result=await Task.Run(()=>MeasureTools(model,prior));
   if(id!=pid)return;
   costs=result;DrawBudget();
   SaveToolFile(CostPath,json.Serialize(result));
  }catch(Exception ex){Record("MCP","工具占用测量失败："+ex.GetBaseException().Message,true);}
  finally{gettingCosts=false;}
 }
 string RouterScript(){
  using(var r=new StreamReader(typeof(Picker).Assembly.GetManifestResourceStream("ToolRouting.js")))
   return r.ReadToEnd().Replace("__MODE__",toolMode).Replace("__LIMIT__",(runningOptions==null?4096:runningOptions.Context).ToString());
 }
 void ReportToolCounts(string raw){
  if(raw.Length>360)return;
  try{
   var data=json.Deserialize<Dictionary<string,int[]>>(raw);
   int[] n;if(data.TryGetValue("managerRequest",out n)){ReportRequest(n);return;}
   if(!data.TryGetValue("managerToolCounts",out n)||n.Length!=4||n.Any(x=>x< -1||x>10000000))return;
   string summary="本轮 "+n[0]+" / "+n[1]+" 个工具"+(n[2]>=0?"  ·  约 "+n[2].ToString("N0")+" tokens":"");
   if(n[3]>0)summary+=n[2]<0?"  ·  测量失败，跳过工具":"  ·  预算跳过 "+n[3]+" 个";
   var label=ChatUI<TextBlock>("RoundTools");label.Text=summary;label.ToolTip=summary;
  }catch(Exception){/* Ignore unrelated messages from the embedded frontend. */}
 }
}
