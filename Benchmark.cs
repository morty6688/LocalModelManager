using System;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Net;
using System.Net.Sockets;
using System.Diagnostics;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Controls;
using System.Web.Script.Serialization;
using Map=System.Collections.Generic.Dictionary<string,object>;

partial class Picker {
 UserControl benchPage;
 Options benchTarget;
 int benchLimit;
 bool fillingBenchmark;
 List<Weight> BenchmarkModels(){
  var models=Inventory().Where(x=>x.Ready).Select(x=>x.Key)
   .Concat(weights.Items.Cast<Weight>().Select(x=>x.FileName))
   .Concat(custom.Select(x=>x.FileName)).Distinct(SamePath).Where(CanSelect)
   .Select(path=>new Weight{FileName=path,Label=Short(path)}).ToList();
  foreach(var group in models.GroupBy(x=>x.Label,SamePath).Where(g=>g.Count()>1))
   foreach(var model in group)model.Label+="  ·  "+Path.GetFileName(Path.GetDirectoryName(model.FileName));
  models.Insert(0,new Weight{Label="跟随测试配置"});
  return models;
 }
 readonly Profile benchDraft=new Profile{Name="预设管理 · 未保存的草稿"};
 T BenchUI<T>(string key) where T:FrameworkElement{return (T)benchPage.FindName(key);}
 ComboBox BenchmarkEdition{get{return BenchUI<ComboBox>("BenchEdition");}}
 string benchmarkBase;
 UserControl OpenBenchmark(){
  if(benchPage==null){
   benchPage=PageView("Benchmark");SetupAbility();
   BenchUI<ComboBox>("BenchSource").SelectionChanged+=(s,e)=>SelectBenchmark();
   BenchUI<ComboBox>("BenchWeights").SelectionChanged+=(s,e)=>SelectBenchmark(true);
   BenchmarkEdition.SelectionChanged+=(s,e)=>SelectBenchmark(true);
   BenchUI<Button>("BenchStart").Click+=(s,e)=>Benchmark();
  }
  var source=BenchUI<ComboBox>("BenchSource");
  var items=new List<Profile>{launcherEntry};
  if(tuning!=null&&dirty)items.Add(benchDraft);
  items.AddRange(custom);items.AddRange(builtins);
  var models=BenchUI<ComboBox>("BenchWeights");
  fillingBenchmark=true;
  try{
   BenchUI<Expander>("MoreContexts").IsExpanded=false;
   benchmarkBase=null;
   BenchmarkEdition.SelectedIndex=0;
   while(BenchmarkEdition.Items.Count>3)BenchmarkEdition.Items.RemoveAt(3);
   foreach(var item in edition.Items.Cast<ComboBoxItem>().Skip(2))
    BenchmarkEdition.Items.Add(new ComboBoxItem{Content=item.Content.ToString(),Tag=item.Tag,ToolTip=item.Tag});
   models.ItemsSource=BenchmarkModels();models.SelectedIndex=0;
   source.ItemsSource=items;source.SelectedIndex=0;
  }finally{fillingBenchmark=false;}
  SelectBenchmark();
  if(abilityMode)LoadAbilityRuns();
  return benchPage;
 }
 void SelectBenchmark(bool preserveSizes=false){
  if(fillingBenchmark||benchCancel!=null)return;
  var models=BenchUI<ComboBox>("BenchWeights");
  var choice=models.SelectedItem as Weight;
  if(choice==null)return;
  models.ToolTip=choice.FileName??"自动使用启动台、预设或草稿中的模型";
  var profile=BenchUI<ComboBox>("BenchSource").SelectedItem as Profile;
  if(profile==null)return;
  var start=BenchUI<Button>("BenchStart");
  var title=BenchUI<TextBlock>("BenchModel");
  var settings=BenchUI<TextBlock>("BenchParams");
  var state=BenchUI<TextBlock>("BenchState");
  var scores=BenchUI<ItemsControl>("Scores");
  var sizes=BenchUI<WrapPanel>("Sizes");
  var prior=preserveSizes&&sizesEdited?BenchmarkSizes():null;
  benchTarget=null;start.IsEnabled=false;title.Text=settings.Text="";scores.ItemsSource=null;
  sizes.Children.Clear();BenchUI<WrapPanel>("ExtraSizes").Children.Clear();
  BenchUI<Expander>("MoreContexts").Visibility=Visibility.Collapsed;
  BenchUI<TextBlock>("SizeCount").Text="";
  BenchUI<TextBlock>("NoScores").Visibility=Visibility.Visible;
  try{
   var o=profile==benchDraft?EditorOptions():Current();
   if(custom.Contains(profile)){
    o=new Options{FileName=profile.FileName,AdapterPath=profile.AdapterPath,Heretic=profile.Heretic,Context=profile.Context,Tune=profile.Parameters};
   }else if(builtins.Contains(profile)){
    o.Context=profile.Context;o.Tune=profile.Parameters;
   }
   bool different=choice.FileName!=null&&!SamePath.Equals(choice.FileName,o.FileName);
   bool dropped=different&&(o.Heretic||o.AdapterPath!=null);
   if(different){o.FileName=choice.FileName;o.Heretic=false;o.AdapterPath=null;}
   if(!CanSelect(o.FileName))throw new IOException("请从测试模型中选择可用的本地模型。");
   fillingBenchmark=true;
   try{
    if(!SamePath.Equals(benchmarkBase,o.FileName)&&BenchmarkEdition.SelectedIndex>=2)
     BenchmarkEdition.SelectedIndex=0;
    benchmarkBase=o.FileName;
    ((ComboBoxItem)BenchmarkEdition.Items[2]).IsEnabled=Compatible(o.FileName);
   }finally{fillingBenchmark=false;}
   if(BenchmarkEdition.SelectedIndex>0){
    o.Heretic=BenchmarkEdition.SelectedIndex==2;
    o.AdapterPath=((ComboBoxItem)BenchmarkEdition.SelectedItem).Tag as string;
    dropped=false;
   }
   title.Text=Short(o.FileName)+"   ·   "+(o.Heretic?"去锁版":o.AdapterPath==null?"原版":Path.GetFileName(o.AdapterPath));
   benchLimit=GgufContext.Read(o.FileName);
   int limit=benchLimit>0?benchLimit:32768;
   if(builtins.Contains(profile)||different)o.Context=o.Context<512?Math.Min(4096,limit):Math.Min(o.Context,limit);
   bool removed=FillBenchmarkSizes(o.Context,prior);
   ShowScores(o,ReadScores(o));
   if(o.Heretic&&!Compatible(o.FileName)||o.AdapterPath!=null&&!File.Exists(o.AdapterPath))throw new IOException("此配置需要的 LoRA 不可用。");
   string args=o.Tune.Apply(LaunchTemplate());
   Func<string,string> option=k=>String.IsNullOrEmpty(Arg(args,k))?"默认":Arg(args,k);
   settings.Text="GPU "+(Arg(args,"-ngl")==""?"自动":option("-ngl")+" 层")+"   ·   KV "+option("-ctk")+"   ·   线程 "+option("-t")+"   ·   Batch "+option("-b")+" / "+option("-ub")+"   ·   FA "+option("-fa");
   state.Text=running?"请先在启动台停止聊天服务。":"模型上下文上限 "+(benchLimit>0?Length(benchLimit):"未知")+"。测试结束后自动释放模型。";
   if(dropped)state.Text+=" 已切换底模，本次不加载原 LoRA。";
   if(removed)state.Text+=" 已移除超出模型上限的档位。";
   benchTarget=o;UpdateSizeCount();
  }catch(Exception ex){title.Text="配置不可用";state.Text=ex.Message;}
  SyncAbilityContext(preserveSizes);
 }


 CancellationTokenSource benchCancel;
 void ShowScores(Options o,string history){
  // The history file belongs to one model. Keep its original two-line records intact.
  string model=Short(o.FileName);
  var lines=history.Replace("\r","").Trim().Split('\n');
  var rows=new List<object>();
  for(int i=0;i+1<lines.Length&&rows.Count<10;i+=2){
   int sep=lines[i].IndexOf('·');
   rows.Add(new{Model=model,Path=o.FileName,
    Time=sep<0?"":lines[i].Substring(0,sep).Trim(),
    Settings=lines[i].Substring(sep+1).Trim(),Result=lines[i+1]});
  }
  BenchUI<ItemsControl>("Scores").ItemsSource=rows;
  BenchUI<TextBlock>("NoScores").Visibility=rows.Count==0?Visibility.Visible:Visibility.Collapsed;
 }
 class BenchResult {
  public string Text{get;set;}
  public string Key{get;set;}
  public int Context{get;set;}
  public Tuning Tune{get;set;}
  public double Speed{get;set;}
  public double First{get;set;}
  public double Gpu{get;set;}
  public double Ram{get;set;}
  public bool Legacy{get;set;}
 }
 // Only the stock edition can be identified without a historical adapter fingerprint.
 static BenchResult LegacyScore(string text){
  var result=new BenchResult{Text=text,Legacy=true};
  var m=System.Text.RegularExpressions.Regex.Match(text,
   @"^[^\n·]+·\s*原版\s*·\s*(q8_0|q4_0|f16)\s*·\s*GPU (自动|\d+)\s*·\s*(\d+) 线程\s*·\s*(\d+)/(\d+)\s*·\s*FA (on|off|auto)\n(\d+[KM]?)\s*·\s*([\d.,]+) tk/s\s*·\s*首 token (\d+) ms\s*·\s*加载 [\d.,]+ s\s*·\s*显存 ([\d.,]+) GiB\s*·\s*内存 ([\d.,]+) GiB\s*·\s*64 tokens$");
  if(!m.Success)return result;
  var a=m.Groups;
  Func<int,double> number=i=>{double n;return double.TryParse(a[i].Value.Replace(',','.'),System.Globalization.NumberStyles.AllowDecimalPoint,System.Globalization.CultureInfo.InvariantCulture,out n)?n:0;};
  result.Context=Tokens(a[7].Value);
  result.Speed=number(8);result.First=number(9);result.Gpu=number(10);result.Ram=number(11);
  result.Tune=new Tuning{KV=a[1].Value,Layers=a[2].Value=="自动"?-1:Tokens(a[2].Value),Threads=Tokens(a[3].Value),Batch=Tokens(a[4].Value),Micro=Tokens(a[5].Value),Flash=a[6].Value};
  return result;
 }
 List<BenchResult> ReadResults(Options o){
  var list=new List<BenchResult>();
  var path=TuneFile(o.FileName,"benchmarks");
  if(!File.Exists(path))return list;
  var data=File.ReadAllText(path).Trim();
  if(data.StartsWith("["))return json.Deserialize<List<BenchResult>>(data).Where(x=>x!=null&&x.Text!=null).Take(10).ToList();
  var lines=(json.Deserialize<string>(data)??"").Replace("\r","").Trim().Split('\n');
  for(int i=0;i+1<lines.Length&&list.Count<10;i+=2)list.Add(LegacyScore(lines[i]+"\n"+lines[i+1]));
  return list;
 }
 static string ScoreText(List<BenchResult> results){return String.Join("\n",results.Select(x=>x.Text));}
 string ReadScores(Options o){
  try{return ScoreText(ReadResults(o));}catch(Exception ex){Record("跑分",ex.Message,true);return "";}
 }

 void BenchNote(string value){
  w.Dispatcher.BeginInvoke(new Action(()=>BenchUI<TextBlock>("BenchState").Text=value));
 }
 static HttpWebRequest LocalRequest(string endpoint,int timeout){
  var r=(HttpWebRequest)WebRequest.Create(endpoint);r.Proxy=null;r.Timeout=r.ReadWriteTimeout=timeout;r.AllowAutoRedirect=false;return r;
 }
 BenchResult RunCase(string args,Options target,CancellationToken token,Action<string> suite=null){
  int ctx=target.Context;
  string device=null;
  int port;
  var listener=new TcpListener(IPAddress.Loopback,0);
  try{listener.Start();port=((IPEndPoint)listener.LocalEndpoint).Port;}finally{listener.Stop();}
  string endpoint="http://127.0.0.1:"+port+"/";
  args=args.Replace("--port 18080 ","--port "+port+" ");
  if(Arg(args,"--port")!=port.ToString()||Arg(args,"--host")!="127.0.0.1"||args.Contains("--mcp-servers"))throw new Exception("无法安全隔离跑分参数。");
  var info=new ProcessStartInfo(exe,args+" --no-webui"){WorkingDirectory=root,UseShellExecute=false,CreateNoWindow=true,RedirectStandardError=true};
  using(var proc=new Process{StartInfo=info})
  using(var stopSample=new CancellationTokenSource()){
   string last="";
   proc.ErrorDataReceived+=(s,e)=>{if(!String.IsNullOrWhiteSpace(e.Data))last=e.Data;};
   token.ThrowIfCancellationRequested();
   proc.Start();
   double gpu=-1,ram=-1;
   Task sampler=null;
   try{
    proc.BeginErrorReadLine();
    if(suite==null)sampler=Task.Run(()=>{
     while(!stopSample.IsCancellationRequested){
      try{
       var sample=new Performance.Sample();sample.Hardware();
       if(engineMemory.Read(this,sample,proc.Id)){
        device=sample.device;gpu=Math.Max(gpu,sample.modelVram);ram=Math.Max(ram,sample.modelRam);
       }
      }catch(Exception){break;}
      if(stopSample.Token.WaitHandle.WaitOne(400))break;
     }
    });
    var load=Stopwatch.StartNew();
    for(;;){
     token.ThrowIfCancellationRequested();
     if(proc.HasExited)throw new Exception("测试引擎提前退出。"+last);
     if(load.Elapsed.TotalSeconds>180)throw new Exception("模型加载超时。");
     try{using(var resp=LocalRequest(endpoint+"health",1200).GetResponse())break;}catch(WebException){}
     token.WaitHandle.WaitOne(250);
    }
    load.Stop();
    if(proc.HasExited)throw new Exception("测试端口冲突。");
    if(suite!=null){suite(endpoint);return null;}
    BenchNote(Length(ctx)+"  ·  正在生成 64 个 token…");
    var serializer=new JavaScriptSerializer();
    var data=utf.GetBytes(serializer.Serialize(new{prompt="List the integers from 1 to 200, separated by commas. Start now: 1, 2,",stream=true,n_predict=64,temperature=0,seed=42,ignore_eos=true,cache_prompt=false}));
    var request=LocalRequest(endpoint+"completion",180000);
    request.Method="POST";request.ContentType="application/json";request.ContentLength=data.Length;
    double first=-1,tps=0;int count=0;
    var clock=Stopwatch.StartNew();
    using(token.Register(()=>request.Abort())){
     using(var output=request.GetRequestStream())output.Write(data,0,data.Length);
     using(var resp=request.GetResponse())
     using(var reader=new StreamReader(resp.GetResponseStream(),Encoding.UTF8)){
      string line;
      while((line=reader.ReadLine())!=null){
       token.ThrowIfCancellationRequested();
       if(!line.StartsWith("data:"))continue;
       string body=line.Substring(5).Trim();
       if(body=="[DONE]")break;
       var item=serializer.Deserialize<Map>(body);
       if(first<0&&item.ContainsKey("content")&&!String.IsNullOrEmpty(item["content"] as string))first=clock.Elapsed.TotalMilliseconds;
       if(item.ContainsKey("timings")){
        var times=item["timings"] as Map;
        if(times!=null&&times.ContainsKey("predicted_per_second")&&times.ContainsKey("predicted_n")){
         tps=Convert.ToDouble(times["predicted_per_second"]);count=Convert.ToInt32(times["predicted_n"]);
        }
       }
      }
     }
    }
    if(first<0||count<=0||tps<=0)throw new Exception("引擎没有返回完整的生成计时。");
    stopSample.Cancel();sampler.Wait();
    ram=Math.Max(ram,proc.PeakWorkingSet64/GiBBytes);
    var result=new BenchResult{Context=ctx,Speed=tps,First=first,Gpu=gpu,Ram=ram,
     Tune=new Tuning{Threads=Tokens(Arg(args,"-t")),Batch=Tokens(Arg(args,"-b")),Micro=Tokens(Arg(args,"-ub")),
      KV=Arg(args,"-ctk"),Flash=Arg(args,"-fa"),Layers=Arg(args,"-ngl")==""?-1:Tokens(Arg(args,"-ngl"))}};
    if(device!=null&&count==64)result.Key=ResourceKey(target,device);
    result.Text=String.Format("{0}   ·   {1:0.0} tk/s   ·   首 token {2:0} ms   ·   加载 {3:0.0} s   ·   显存 {4}   ·   内存 {5:0.00} GiB   ·   {6} tokens",Length(ctx),tps,first,load.Elapsed.TotalSeconds,gpu<0?"—":gpu.ToString("0.00")+" GiB",ram,count);
    return result;
   }finally{
    stopSample.Cancel();
    if(sampler!=null)sampler.Wait();
    if(!proc.HasExited){proc.Kill();proc.WaitForExit(5000);}
   }
  }
 }
 bool sizesEdited;
 IEnumerable<CheckBox> SizeBoxes(){
  return BenchUI<WrapPanel>("Sizes").Children.OfType<CheckBox>().Concat(BenchUI<WrapPanel>("ExtraSizes").Children.OfType<CheckBox>());
 }
 int[] BenchmarkSizes(){
  return SizeBoxes().Where(x=>x.IsChecked==true).Select(x=>(int)x.Tag).OrderBy(n=>n).ToArray();
 }
 bool FillBenchmarkSizes(int context,int[] prior){
  int max=benchLimit>0?benchLimit:UnknownMax;
  var selected=(prior??new int[0]).Where(n=>n>=512&&n<=max).ToArray();
  sizesEdited=prior!=null&&(prior.Length==0||selected.Length>0);
  var choices=levels.Concat(new[]{max,context}).Concat(selected).Where(n=>n>=512&&n<=max).Distinct().OrderBy(n=>n);
  var common=CommonContexts(benchLimit,Math.Min(context,max));
  var extra=BenchUI<WrapPanel>("ExtraSizes");
  foreach(int n in choices){
   var box=new CheckBox{Content=Length(n),Tag=n,MinWidth=84,Padding=new Thickness(4,0,6,0),Margin=new Thickness(0,5,0,5),
    VerticalContentAlignment=VerticalAlignment.Center,IsChecked=sizesEdited?selected.Contains(n):n==Math.Min(context,max)};
   box.Checked+=SizeChanged;box.Unchecked+=SizeChanged;
   (common.Contains(n)?BenchUI<WrapPanel>("Sizes"):extra).Children.Add(box);
  }
  BenchUI<Expander>("MoreContexts").Visibility=extra.Children.Count>0?Visibility.Visible:Visibility.Collapsed;
  return prior!=null&&selected.Length!=prior.Length;
 }
 void SizeChanged(object sender,RoutedEventArgs e){sizesEdited=true;UpdateSizeCount();}
 void UpdateSizeCount(){
  var other=BenchUI<WrapPanel>("ExtraSizes").Children.OfType<CheckBox>().Where(x=>x.IsChecked==true).Select(x=>x.Content.ToString()).ToArray();
  BenchUI<Expander>("MoreContexts").Header=other.Length==0?"更多档位":"更多档位  ·  已选 "+String.Join("、",other);
  int count=BenchmarkSizes().Length;
  foreach(var box in SizeBoxes())
   box.IsEnabled=count<4||box.IsChecked==true;
  BenchUI<TextBlock>("SizeCount").Text="已选 "+count+" / 4"+(count==4?"  ·  取消一档可更换":"");
  BenchUI<Button>("BenchStart").IsEnabled=benchTarget!=null&&count>=1&&count<=4;
 }
 async void Benchmark(){
  var btn=BenchUI<Button>("BenchStart");var status=BenchUI<TextBlock>("BenchState");
  if(benchCancel!=null){benchCancel.Cancel();btn.IsEnabled=false;status.Text="正在释放测试模型…";return;}
  if(busy||checking||running){status.Text=running?"先在启动台停止聊天服务，再运行测试。":"正在检查服务，请稍后重试。";return;}
  var sizes=BenchUI<StackPanel>("SizeGroups");
  var o=benchTarget;
  if(o==null)return;
  var list=BenchmarkSizes();
  if(list.Length==0||list.Length>4||list.Any(n=>ContextError(n,benchLimit)!=null)){status.Text="请勾选 1 至 4 个模型支持的上下文长度。";return;}
  if(panel!=null&&panel.Active){status.Text="请等待下载任务结束。";return;}
  benchCancel=new CancellationTokenSource();var token=benchCancel.Token;
  BenchUI<Button>("AbilityTab").IsEnabled=false;
  Lock(true);BenchmarkEdition.IsEnabled=BenchUI<ComboBox>("BenchWeights").IsEnabled=BenchUI<ComboBox>("BenchSource").IsEnabled=sizes.IsEnabled=false;
  btn.Content="取消跑分";BenchUI<ProgressBar>("BenchProgress").Visibility=Visibility.Visible;
  try{
   if(await Task.Run(()=>Existing()!=null))throw new Exception("检测到正在运行的服务，未启动跑分。");
   var history=ReadResults(o);
   for(int i=0;i<list.Length;i++){
    token.ThrowIfCancellationRequested();
    o.Context=list[i];
    status.Text=(i+1)+" / "+list.Length+"    正在加载 "+Length(o.Context)+"…";
    string args=Arguments(o,true);
    var value=await Task.Run(()=>RunCase(args,o,token));
    string row=DateTime.Now.ToString("MM-dd HH:mm")+"   ·   "+(o.Heretic?"去锁版":o.AdapterPath==null?"原版":Path.GetFileName(o.AdapterPath))+"   ·   "+Arg(args,"-ctk")+"   ·   GPU "+(Arg(args,"-ngl")==""?"自动":Arg(args,"-ngl"))+"   ·   "+Arg(args,"-t")+" 线程   ·   "+Arg(args,"-b")+"/"+Arg(args,"-ub")+"   ·   FA "+Arg(args,"-fa")+"\n"+value.Text;
    value.Text=row;
    history.Insert(0,value);
    if(history.Count>10)history.RemoveAt(10);
    ShowScores(o,ScoreText(history));
    SaveResourceFile(TuneFile(o.FileName,"benchmarks"),history);
   }
   status.Text="已完成，已释放测试模型。保留本模型最近 10 条结果。";
  }catch(Exception ex){status.Text=token.IsCancellationRequested?"已取消，测试模型已释放。":"跑分中止 · "+ex.Message;Record("跑分",status.Text,!token.IsCancellationRequested);}
  finally{
   benchCancel.Dispose();benchCancel=null;Lock(false);
   BenchmarkEdition.IsEnabled=BenchUI<ComboBox>("BenchWeights").IsEnabled=BenchUI<ComboBox>("BenchSource").IsEnabled=sizes.IsEnabled=btn.IsEnabled=true;
   BenchUI<ProgressBar>("BenchProgress").Visibility=Visibility.Collapsed;btn.Content="开始测速";BenchUI<Button>("AbilityTab").IsEnabled=true;
  }
 }
}
