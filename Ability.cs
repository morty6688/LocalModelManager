using System;
using System.IO;
using System.Linq;
using System.Net;
using System.Text;
using System.Globalization;
using System.Diagnostics;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Web.Script.Serialization;
using Map=System.Collections.Generic.Dictionary<string,object>;

partial class Picker {
 static readonly string[] Tasks64={"01-logic","02-coding","03-debug","04-format","long-8k","long-30k","long-55k"};
 static readonly string[] SkillNames={"逻辑推理","代码生成","代码排错","指令遵循","长文 8K","长文 30K","长文 55K"};
 static string SuiteFile(string file){
  using(var reader=new StreamReader(typeof(Picker).Assembly.GetManifestResourceStream("suite."+file),Encoding.UTF8))
   return reader.ReadToEnd().Replace("\r\n","\n");
 }
 class Answer {
  public string Text{get;set;}
  public string Note{get;set;}
  public string Finish{get;set;}
  public double? Points{get;set;}
  public int Input{get;set;}
  public int Output{get;set;}
  public double First{get;set;}
  public double Seconds{get;set;}
  public double Speed{get;set;}
 }
 class Assessment {
  public bool Pro{get;set;}
  public string Model{get;set;}
  public string Edition{get;set;}
  public string Settings{get;set;}
  public string Started{get;set;}
  public string Engine{get;set;}
  public int Context{get;set;}
  public string Status{get;set;}
  public Answer[] Answers{get;set;}
  internal string FilePath;
  public override string ToString(){return Edition+" · "+Model+" · "+Length(Context)+" · "+Started;}
 }
 bool abilityMode,changingRuns;
 int reviewIndex;
 string AbilityDir{get{return SettingFile(@"benchmarks\ability-v1");}}
 ComboBox AbilityContext{get{return BenchUI<ComboBox>("AbilityContext");}}
 IEnumerable<CheckBox> Questions{get{return BenchUI<WrapPanel>("AbilityTasks").Children.OfType<CheckBox>();}}
 void SetupAbility(){
  BenchUI<Button>("HardwareTab").Click+=(s,e)=>ModeForBench(false);
  BenchUI<Button>("AbilityTab").Click+=(s,e)=>ModeForBench(true);
  BenchUI<Button>("AbilityStart").Click+=(s,e)=>TestAbility();
  for(int i=0;i<Tasks64.Length;i++){
   var box=new CheckBox{Content=SkillNames[i],Tag=i,IsChecked=true,Margin=new Thickness(0,4,15,4),VerticalContentAlignment=VerticalAlignment.Center};
   box.Checked+=QuestionChanged;box.Unchecked+=QuestionChanged;
   BenchUI<WrapPanel>("AbilityTasks").Children.Add(box);
  }
  foreach(string key in new[]{"RunA","RunB"})BenchUI<ComboBox>(key).SelectionChanged+=(s,e)=>{if(!changingRuns)CompareRuns();};
  BenchUI<ComboBox>("Suite").SelectionChanged+=(s,e)=>ChangeSuite();
  ChangeSuite();
  ModeForBench(false);
 }
 void QuestionChanged(object sender,RoutedEventArgs e){EnableAbility();}
 void EnableAbility(){
  BenchUI<Button>("AbilityStart").IsEnabled=benchTarget!=null&&Questions.Any(q=>q.IsChecked==true);
 }
 void SyncAbilityContext(bool preserve){
  var old=AbilityContext.SelectedItem as string;
  var choices=SizeBoxes().Select(x=>(int)x.Tag).OrderBy(x=>x).Select(Length).ToList();
  AbilityContext.ItemsSource=choices;
  AbilityContext.SelectedItem=preserve&&choices.Contains(old)?old:benchTarget==null?null:Length(benchTarget.Context);
  if(AbilityContext.SelectedIndex<0&&choices.Count>0)AbilityContext.SelectedIndex=choices.Count-1;
  EnableAbility();
 }
 void ModeForBench(bool ability){
  if(benchCancel!=null)return;
  abilityMode=ability;
  foreach(var name in new[]{"Hardware","Ability"}){
   bool selected=ability==(name=="Ability");
   var tab=BenchUI<Button>(name+"Tab");
   tab.Background=Ink(selected?"#DFF5F0":"#FFFFFF");tab.Foreground=Ink(selected?"#087765":"#41586D");
   tab.FontWeight=selected?FontWeights.Bold:FontWeights.Normal;
   foreach(var suffix in new[]{"Setup","History"})
    BenchUI<FrameworkElement>(name+suffix).Visibility=selected?Visibility.Visible:Visibility.Collapsed;
  }
  BenchUI<TextBlock>("BenchIntro").Text=ability?
   "用固定题目比较模型和版本的答题质量。每题独立请求，不启用 MCP，不自动执行生成的代码。":
   "比较不同上下文长度下的生成速度、首字延迟和资源占用。使用固定短提示，不评判回答质量。";
  if(benchTarget!=null)SelectBenchmark(true);
  if(ability)LoadAbilityRuns();
 }
 static Map RequestJson(string url,object body,CancellationToken token){
  var r=LocalRequest(url,30000);
  var js=new JavaScriptSerializer{MaxJsonLength=8*1024*1024};
  using(token.Register(()=>r.Abort())){
   if(body!=null){
    byte[] data=Encoding.UTF8.GetBytes(js.Serialize(body));
    r.Method="POST";r.ContentType="application/json";r.ContentLength=data.Length;
    using(var output=r.GetRequestStream())output.Write(data,0,data.Length);
   }
   using(var resp=r.GetResponse())using(var reader=new StreamReader(resp.GetResponseStream()))
    return (Map)js.DeserializeObject(reader.ReadToEnd());
  }
 }
 static object Field(Map m,string k){object value;return m!=null&&m.TryGetValue(k,out value)?value:null;}
 static Answer AskAbility(string endpoint,string model,int ctx,int i,bool high,bool pro,CancellationToken token){
  var text=SuiteFile(TaskFile(pro,i));
  var tokens=(object[])RequestJson(endpoint+"tokenize",new{content=text,add_special=false},token)["tokens"];
  int budget=Math.Min(8192,ctx-tokens.Length-128);
  if(budget<256)return new Answer{Note="跳过 · 题目约 "+tokens.Length+" tokens，窗口不足"};
  var js=new JavaScriptSerializer();
  var payload=new Map{{"model",model},{"messages",new[]{new{role="user",content=text}}},{"stream",true},
   {"stream_options",new{include_usage=true}},{"temperature",0.6},{"top_p",0.95},{"seed",42},{"max_tokens",budget},
   {"cache_prompt",false},{"reasoning_format","deepseek"}};
  if(high)payload["chat_template_kwargs"]=new{reasoning_effort="high"};
  var bytes=Encoding.UTF8.GetBytes(js.Serialize(payload));
  var req=LocalRequest(endpoint+"v1/chat/completions",2400000);
  req.ReadWriteTimeout=2400000;req.Method="POST";req.ContentType="application/json";req.ContentLength=bytes.Length;
  var result=new Answer();var answer=new StringBuilder();var watch=Stopwatch.StartNew();
  using(token.Register(()=>req.Abort())){
   using(var output=req.GetRequestStream())output.Write(bytes,0,bytes.Length);
   using(var resp=req.GetResponse())using(var reader=new StreamReader(resp.GetResponseStream(),Encoding.UTF8)){
    string line;
    while((line=reader.ReadLine())!=null){
     token.ThrowIfCancellationRequested();
     if(!line.StartsWith("data:"))continue;
     string body=line.Substring(5).Trim();if(body=="[DONE]")break;
     var ev=(Map)js.DeserializeObject(body);
     if(ev.ContainsKey("error"))throw new IOException("引擎返回错误");
     var usage=Field(ev,"usage") as Map;
     if(usage!=null){
      result.Input=Convert.ToInt32(Field(usage,"prompt_tokens"));
      result.Output=Convert.ToInt32(Field(usage,"completion_tokens"));
     }
     var timings=Field(ev,"timings") as Map;
     if(timings!=null)result.Speed=Convert.ToDouble(Field(timings,"predicted_per_second"));
     var choices=Field(ev,"choices") as object[];
     if(choices==null||choices.Length==0)continue;
     var choice=choices[0] as Map;
     var delta=Field(choice,"delta") as Map;
     var chunk=Field(delta,"content") as string;
     if(result.First==0&&(!String.IsNullOrEmpty(chunk)||!String.IsNullOrEmpty(Field(delta,"reasoning_content") as string)))
      result.First=watch.Elapsed.TotalSeconds;
     answer.Append(chunk);
     result.Finish=Field(choice,"finish_reason") as string??result.Finish;
    }
   }
  }
  result.Seconds=watch.Elapsed.TotalSeconds;
  if(String.IsNullOrEmpty(result.Finish)||result.Input<tokens.Length)throw new IOException("未收到完整的输入计时或结束标记");
  string raw=answer.ToString();
  int end=raw.LastIndexOf("</think>",StringComparison.Ordinal);
  if(end>=0)raw=raw.Substring(end+8);
  int start=raw.IndexOf("<think>",StringComparison.Ordinal);
  result.Text=(start<0?raw:raw.Substring(0,start)).Trim();
  result.Note=result.Finish=="length"?"输出达到上限。":"";
  if(pro||i>=3)Grade(i,result,pro);
  return result;
 }

 // Only evaluate data. Model-generated source code is never compiled or run.
 static bool Numeric(object x){return x is int||x is long||x is decimal||x is double;}
 static bool MatchesValue(object x,object y){
  if(Numeric(x)&&Numeric(y))return Convert.ToDecimal(x)==Convert.ToDecimal(y);
  return Object.Equals(x,y);
 }
 static string Compact(string s){
  var b=new StringBuilder();bool quote=false,slash=false;
  foreach(char ch in s){
   if(quote||!Char.IsWhiteSpace(ch))b.Append(ch);
   if(!slash&&ch=='"')quote=!quote;
   slash=!slash&&ch=='\\';
  }
  return b.ToString();
 }
 static void Grade(int i,Answer a,bool pro){
  a.Points=0;
  try{
   var js=new JavaScriptSerializer{RecursionLimit=16};
   bool array=!pro&&i==3;
   int start=a.Text.IndexOf(array?'[':'{'),end=a.Text.LastIndexOf(array?']':'}');
   if(start<0||end<start)throw new FormatException();
   var parsed=js.DeserializeObject(a.Text.Substring(start,end-start+1));
   bool pure=Compact(a.Text)==Compact(js.Serialize(parsed));
   if(array){
    var values=((object[])parsed).Cast<Map>().ToArray();
    var ids=values.Select(v=>Field(v,"id")).ToArray();
    bool ordered=ids.SequenceEqual(new object[]{15,2,12});
    bool right=values.Length==3&&new[]{15,2,12}.All(n=>ids.Contains(n));
    var rows=values.OrderBy(v=>Convert.ToInt32(Field(v,"id"))).ToArray();
    bool owners=right&&rows.All(v=>v.ContainsKey("owner"))&&rows.Select(v=>v["owner"]).SequenceEqual(new object[]{null,"小何","小周"});
    bool hours=right&&rows.All(v=>v.Count==3&&v.ContainsKey("owner")&&Numeric(Field(v,"hours")))&&rows.Select(v=>Convert.ToDecimal(v["hours"])).SequenceEqual(new[]{0.75m,1.25m,0m});
    string[] labels={"纯 JSON","编号","排序","负责人","字段与数值"};
    var missed=labels.Where((s,n)=>!new[]{pure,right,ordered,owners,hours}[n]).ToArray();
    a.Points=10-2*missed.Length;
    a.Note+=missed.Length==0?"五项均正确":"未通过 · "+String.Join("、",missed);
    return;
   }
   var obj=(Map)parsed;
   var expected=pro?js.Deserialize<Map>(SuiteFile("key"+(i+1)+".json")):
    new Map{{"bin","B-17"},{"seal","KZ-7319"},{"qty",184},{"price",37},{"carrier","青岚物流"},{"total",6808},{"insurance",null}};
   var wrong=expected.Keys.Where(k=>!obj.ContainsKey(k)||!MatchesValue(obj[k],expected[k])).ToList();
   int correct=expected.Count-wrong.Count;
   if(pro){
    a.Points=correct*2;
    a.Note+=correct+" / 5 项正确"+(wrong.Count==0?"":" · 错漏 "+String.Join("、",wrong))+
      (pure&&obj.Count==expected.Count?"":" · 格式偏差，按字段计分");
   }else{
    var refs=new[]{new[]{157,4,138,100,66},new[]{590,12,519,377,248},new[]{1064,22,936,681,447}}[i-4];
    var evidence=Field(obj,"evidence") as object[]??new object[0];
    int lines=refs.Where((v,k)=>k<evidence.Length&&Object.Equals(evidence[k],v)).Count();
    bool valid=pure&&obj.Keys.SequenceEqual(expected.Keys.Concat(new[]{"evidence"}))&&evidence.Length==5&&evidence.All(n=>n is int);
    a.Points=Math.Round(correct+lines*0.4+(valid?1:0),1);
    a.Note+="字段 "+correct+"/7 · 证据 "+lines+"/5 · 格式 "+(valid?"通过":"未通过")+(wrong.Count==0?"":" · 错漏 "+String.Join("、",wrong));
   }
  }catch(Exception){a.Note+="无法解析要求的 JSON。";}
 }
 void RunAbility(string endpoint,Assessment run,int[] selected,CancellationToken token){
  var props=RequestJson(endpoint+"props",null,token);
  run.Engine=Convert.ToString(Field(props,"build_info"));
  var defaults=Field(props,"default_generation_settings") as Map;
  int limit=Convert.ToInt32(Field(defaults,"n_ctx"));
  if(limit>0&&limit<run.Context)throw new IOException("实际上下文小于所选窗口，请检查引擎配置。");
  bool high=Convert.ToString(Field(props,"chat_template")).Contains("reasoning_effort")&&
   Convert.ToString(Field(props,"chat_template")).Contains("high");
  run.Settings+=high?" · High":" · 模板默认推理";
  int finished=0;
  foreach(int i in selected){
   token.ThrowIfCancellationRequested();
   BenchNote((++finished)+" / "+selected.Length+"  ·  "+Names(run.Pro)[i]+"  ·  正在处理题目，长文可能需要数分钟…");
   try{
    run.Answers[i]=AskAbility(endpoint,Convert.ToString(props["model_alias"]),run.Context,i,high,run.Pro,token);
   }catch(Exception ex){
    token.ThrowIfCancellationRequested();
    run.Answers[i]=new Answer{Note="失败 · "+ex.Message};
   }
   SaveResourceFile(run.FilePath,run);
  }
 }
 async void TestAbility(){
  var start=BenchUI<Button>("AbilityStart");
  var state=BenchUI<TextBlock>("BenchState");
  if(benchCancel!=null){benchCancel.Cancel();start.IsEnabled=false;state.Text="取消中，正在释放模型…";return;}
  if(busy||checking||running||panel!=null&&panel.Active){state.Text=running?"请先在启动台停止聊天服务。":"请等待当前任务完成。";return;}
  var o=benchTarget;
  if(o==null)return;
  int ctx=Tokens(AbilityContext.Text);
  string error=ContextError(ctx,benchLimit);
  if(error!=null){state.Text=error;return;}
  int[] selected=Questions.Where(x=>x.IsChecked==true).Select(x=>(int)x.Tag).ToArray();
  if(selected.Length==0)return;
  o=new Options{Context=ctx,FileName=o.FileName,Heretic=o.Heretic,AdapterPath=o.AdapterPath,Tune=o.Tune};
  var run=new Assessment{Started=DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss"),Model=Short(o.FileName),Pro=Advanced,
   Edition=o.Heretic?"去锁版":o.AdapterPath==null?"原版":Path.GetFileName(o.AdapterPath),Context=ctx,
   Settings=BenchUI<TextBlock>("BenchParams").Text,Answers=new Answer[7],Status="未完成",
   FilePath=Path.Combine(AbilityDir,Guid.NewGuid().ToString("N")+".json")};
  var controls=new[]{"HardwareTab","BenchSource","BenchWeights","BenchEdition","AbilityContext","AbilityTasks","Suite","AbilityHistory"}
   .Select(k=>BenchUI<FrameworkElement>(k)).ToArray();
  benchCancel=new CancellationTokenSource();var token=benchCancel.Token;
  Lock(true);foreach(var c in controls)c.IsEnabled=false;
  start.Content="取消测试";state.Text="正在加载 "+Length(ctx)+"…";
  BenchUI<ProgressBar>("BenchProgress").Visibility=Visibility.Visible;
  try{
   if(await Task.Run(()=>Existing()!=null))throw new IOException("请先停止运行中的服务。");
   string args=Arguments(o,true);
   await Task.Run(()=>RunCase(args,o,token,endpoint=>RunAbility(endpoint,run,selected,token)));
   token.ThrowIfCancellationRequested();
   int done=run.Answers.Count(x=>x!=null&&x.Finish!=null);
   int pending=run.Answers.Count(x=>x!=null&&x.Finish!=null&&!x.Points.HasValue);
   run.Status=done==selected.Length?"完成":"部分完成";
   state.Text="完成 "+done+" / "+selected.Length+" 题，已释放模型。"+(pending==0?"":"有 "+pending+" 题待复核。")+
    (done<selected.Length?"请查看跳过或失败的题目。":"");
  }catch(Exception ex){
   run.Status=token.IsCancellationRequested?"已取消":"中止";
   state.Text=token.IsCancellationRequested?"已取消，保留已完成题目。":"能力测试中止 · "+ex.Message;
  }finally{
   benchCancel.Dispose();benchCancel=null;Lock(false);
   foreach(var c in controls)c.IsEnabled=true;
   start.Content="开始能力测试";EnableAbility();
   BenchUI<ProgressBar>("BenchProgress").Visibility=Visibility.Collapsed;
   if(run.Answers.Any(x=>x!=null)){
    try{SaveResourceFile(run.FilePath,run);LoadAbilityRuns(run.FilePath);}
    catch(Exception ex){state.Text="成绩保存失败 · "+ex.Message;}
   }
  }
 }

 static readonly string[] ProNames={"代码追踪","约束优化","SQL 推演","路径规划","版本检索","跨版差值","回滚核对"};
 static string[] Names(bool pro){return pro?ProNames:SkillNames;}
 static string TaskFile(bool pro,int i){return (pro?"pro"+(i+1):Tasks64[i])+".txt";}
 bool Advanced{get{return BenchUI<ComboBox>("Suite").SelectedIndex==0;}}
 void ChangeSuite(){
  reviewIndex=0;
  foreach(var box in Questions){box.Content=Names(Advanced)[(int)box.Tag];box.IsChecked=true;}
  BenchUI<TextBlock>("SuiteInfo").Text=Advanced?
   "7 题共 70 分，每题 5 项自动评分。末三题为逐渐加长的日志，完整测试建议 64K 以上。窗口不足会跳过。":
   "7 题共 70 分。指令遵循和长文自动评分，前三题需复核。完整测试建议 64K 以上，窗口不足会跳过。";
  LoadAbilityRuns();
 }
 void LoadAbilityRuns(string preferred=null){
  var runs=new List<Assessment>();
  try{
   if(Directory.Exists(AbilityDir))foreach(string path in Directory.GetFiles(AbilityDir,"*.json")){
    try{
     var run=json.Deserialize<Assessment>(File.ReadAllText(path));
     if(run!=null&&run.Pro==Advanced&&run.Answers!=null&&run.Answers.Length==7){run.FilePath=path;runs.Add(run);}
    }catch(Exception ex){System.Diagnostics.Trace.WriteLine(ex);}
   }
  }catch(Exception ex){BenchUI<TextBlock>("BenchState").Text=ex.Message;}
  runs=runs.OrderByDescending(x=>x.FilePath==preferred).ThenByDescending(x=>x.Started).ToList();
  changingRuns=true;
  try{
   int col=0;
   foreach(string key in new[]{"RunA","RunB"}){
    var box=BenchUI<ComboBox>(key);box.ItemsSource=runs.ToList();
    box.SelectedIndex=runs.Count>col?col:-1;col++;
   }
  }finally{changingRuns=false;}
  BenchUI<TextBlock>("AbilityEmpty").Visibility=runs.Count==0?Visibility.Visible:Visibility.Collapsed;
  BenchUI<StackPanel>("CompareArea").Visibility=runs.Count==0?Visibility.Collapsed:Visibility.Visible;
  if(runs.Count>0)CompareRuns();
 }
 static string Fraction(double n,int count){return n.ToString("0.#")+" / "+count*10;}
 static string ResultLine(Answer x){
  if(x==null)return "未选测";
  if(x.Finish==null)return x.Note;
  return (x.Points.HasValue?x.Points.Value.ToString("0.#")+" 分":"待复核")+"   ·   "+x.Seconds.ToString("0.#")+" s   ·   "+
   (x.Speed>0?x.Speed.ToString("0.#")+" t/s":"速度未知");
 }
 static void PutCell(Grid grid,UIElement value,int col,int row){
  while(grid.RowDefinitions.Count<=row)grid.RowDefinitions.Add(new RowDefinition{Height=GridLength.Auto});
  Grid.SetRow(value,row);Grid.SetColumn(value,col);grid.Children.Add(value);
 }
 static TextBlock ResultText(string text,bool strong=false){
  return new TextBlock{Text=text,TextWrapping=TextWrapping.Wrap,VerticalAlignment=VerticalAlignment.Center,
   FontSize=13,Foreground=Ink(strong?"#086B5A":"#43586C"),FontWeight=strong?FontWeights.DemiBold:FontWeights.Normal,Margin=new Thickness(4,5,4,5)};
 }
 void CompareRuns(){
  var a=BenchUI<ComboBox>("RunA").SelectedItem as Assessment;
  var b=BenchUI<ComboBox>("RunB").SelectedItem as Assessment;
  if(a==null)return;
  var grid=BenchUI<Grid>("ScoreGrid");grid.Children.Clear();grid.RowDefinitions.Clear();
  var compare=BenchUI<TextBlock>("Delta");
  int[] common=Enumerable.Range(0,7).Where(i=>a.Answers[i]!=null&&a.Answers[i].Points.HasValue&&
    b!=null&&b.Answers[i]!=null&&b.Answers[i].Points.HasValue).ToArray();
  if(b==null)compare.Text="已有一轮记录。切换模型或版本完成下一轮即可对比。";
  else if(a==b)compare.Text="两列选择了同一轮，请更换其中一列。";
  else if(common.Length==0)compare.Text="暂无共同已评分题目，请先复核或补测相同题目。";
  else{
   double left=common.Sum(i=>a.Answers[i].Points.Value),right=common.Sum(i=>b.Answers[i].Points.Value);
   compare.Text=String.Format("共同 {0} 题    A  {1}     B  {2}     {3}",common.Length,Fraction(left,common.Length),Fraction(right,common.Length),
    Math.Abs(left-right)<0.001?"平分":(left>right?"A":"B")+" 领先 "+Math.Abs(left-right).ToString("0.#")+" 分");
  }
  if(b!=null&&(a.Context!=b.Context||a.Engine!=b.Engine||a.Settings!=b.Settings))compare.Text+="   ·   测试配置有差异";
  PutCell(grid,ResultText("已评分",true),0,0);
  var answers=BenchUI<Grid>("Answers");answers.Children.Clear();answers.RowDefinitions.Clear();
  for(int i=0;i<7;i++){
   int index=i;
   var btn=new Button{Content=Names(Advanced)[i]+"  ›",Padding=new Thickness(4,3,4,3),Margin=new Thickness(0,2,6,2),Foreground=Ink("#087765")};
   btn.Click+=(s,e)=>{reviewIndex=index;BenchUI<Expander>("Review").IsExpanded=true;CompareRuns();BenchUI<Expander>("Review").BringIntoView();};
   PutCell(grid,btn,0,i+1);
  }
  int col=0;
  foreach(var run in new[]{a,b}){
   col++;if(run==null)continue;
   var scored=run.Answers.Where(x=>x!=null&&x.Points.HasValue).ToList();
   var complete=run.Answers.Where(x=>x!=null&&x.Finish!=null).ToList();
   string summary=(col==1?"A  ":"B  ")+run.Edition+" · "+Length(run.Context)+" · "+(scored.Count==0?"暂无评分":Fraction(scored.Sum(x=>x.Points.Value),scored.Count))+
     "\n"+run.Model+"\n"+run.Status+" "+complete.Count+" 题 · "+complete.Sum(x=>x.Seconds).ToString("0.#")+" s";
   var header=ResultText(summary,true);header.ToolTip=run.Started+"\n"+run.Engine+"\n"+run.Settings;
   PutCell(grid,header,col,0);
   for(int i=0;i<7;i++)PutCell(grid,ResultText(ResultLine(run.Answers[i])),col,i+1);
   PutCell(answers,ReviewPane(run,col),col-1,0);
  }
  BenchUI<Expander>("Review").Header=Names(Advanced)[reviewIndex]+" · 回答与评分";
  var rubric=BenchUI<TextBox>("Rubric");
  string guide;
  if(Advanced)guide="每个字段 2 分，比较整数值。参考答案\n"+SuiteFile("key"+(reviewIndex+1)+".json");
  else if(reviewIndex>=4)guide=SuiteFile("long.txt");
  else{
   var sections=System.Text.RegularExpressions.Regex.Split(SuiteFile("short.txt"),@"\n\n(?=0[234] )");
   guide=sections[reviewIndex];
   if(reviewIndex==1)guide+="\n"+SuiteFile("02-reference.txt")+"\n"+SuiteFile("02-cases.json");
  }
  string prompt=SuiteFile(TaskFile(Advanced,reviewIndex));
  rubric.Text=guide+"\n\n"+(prompt.Length>4000?prompt.Substring(0,450)+"\n… 日志节选 …\n"+prompt.Substring(prompt.Length-450):prompt);
  rubric.ScrollToHome();
 }
 StackPanel ReviewPane(Assessment run,int col){
  var panel=new StackPanel{Margin=new Thickness(4)};
  panel.Children.Add(ResultText((col==1?"A  ":"B  ")+run.Model+" · "+run.Edition,true));
  var x=run.Answers[reviewIndex];
  if(x==null||x.Finish==null){panel.Children.Add(ResultText(ResultLine(x)));return panel;}
  panel.Children.Add(ResultText(String.Format("输入 {0} · 生成 {1} · 首响应 {2:0.00} s\n{3}",x.Input,x.Output,x.First,x.Note)));
  if(!run.Pro&&reviewIndex<3){
   var mark=new ComboBox{MinHeight=32,Margin=new Thickness(0,0,0,7)};
   mark.Items.Add("待复核 · 选择分数自动保存");
   for(int n=0;n<=10;n++)mark.Items.Add(n+" / 10 分");
   mark.SelectedIndex=x.Points.HasValue?(int)x.Points.Value+1:0;
   mark.SelectionChanged+=(s,e)=>{
    var old=x.Points;
    x.Points=mark.SelectedIndex<=0?(double?)null:mark.SelectedIndex-1;
    try{SaveResourceFile(run.FilePath,run);}
    catch(Exception err){x.Points=old;BenchUI<TextBlock>("BenchState").Text=err.Message;}
    CompareRuns();
   };
   panel.Children.Add(mark);
  }
  panel.Children.Add(new TextBox{Text=String.IsNullOrEmpty(x.Text)?"未生成最终回答":x.Text,IsReadOnly=true,TextWrapping=TextWrapping.Wrap,
   Height=230,VerticalScrollBarVisibility=ScrollBarVisibility.Auto,Padding=new Thickness(8)});
  return panel;
 }
}
