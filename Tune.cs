using System;
using System.IO;
using System.Linq;
using System.Collections.Generic;
using System.Threading.Tasks;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Controls;

partial class Picker {
 class Tuning {
  public int Threads{get;set;}
  public int Batch{get;set;}
  public int Micro{get;set;}
  public int Layers{get;set;}
  public string Flash{get;set;}
  public string KV{get;set;}
  public Tuning(){Layers=-1;Flash="";KV="";}
  public void Validate(){
   if(Threads<0||Threads>256||Batch<0||Batch>4096||Micro<0||Micro>4096||Layers< -1||Layers>999||
      !new[]{"","on","off","auto"}.Contains(Flash)||!new[]{"","q8_0","q4_0","f16"}.Contains(KV))
    throw new Exception("推理参数超出范围，请恢复引擎配置。");
   if(Micro>0&&Batch>0&&Micro>Batch)throw new Exception("微批大小不能超过批大小。");
  }
  static string Set(string args,string flag,string value){
   if(String.IsNullOrEmpty(value))return args;
   return Regex.Replace(args,@"(?<!\S)"+Regex.Escape(flag)+@"\s+\S+(?=\s|$)","").TrimEnd()+" "+flag+" "+value;
  }
  public string Apply(string line){
   Validate();
   if(Threads>0)line=Set(line,"-t",Threads.ToString());
   if(Batch>0)line=Set(line,"-b",Batch.ToString());
   if(Micro>0)line=Set(line,"-ub",Micro.ToString());
   if(Layers>=0)line=Set(Set(line,"-ngl",Layers.ToString()),"--fit","off");
   line=Set(Set(Set(line,"-fa",Flash),"-ctk",KV),"-ctv",KV);
   if(Arg(line,"-fa")=="off"&&Arg(line,"-ctv").StartsWith("q"))throw new Exception("关闭 Flash Attention 请先选择 f16 缓存。");
   if(Tokens(Arg(line,"-ub"))>Tokens(Arg(line,"-b"))&&Tokens(Arg(line,"-b"))>0)throw new Exception("微批大小不能超过批大小。");
   return line;
  }
 }
 string LaunchTemplate(){
  string prefix=SharedConfig?@"engine\bin\llama-server.exe ":@"bin\llama-server.exe ";
  string line=File.ReadLines(SettingFile("launch.cmd")).First(x=>x.StartsWith(prefix));
  return line.Substring(line.IndexOf("--host",StringComparison.Ordinal));
 }
 static string TuneFingerprint(string args){
  return String.Join("|",new[]{"-ngl","-fa","-ctk","-ctv","-b","-ub","-t","--fit"}.Select(k=>Arg(args,k)));
 }
 string TuneSuffix(Options o){
  string line=LaunchTemplate();
  var key=TuneFingerprint(o.LiveArgs??o.Tune.Apply(line));
  return key==TuneFingerprint(line)?"":"\n"+key;
 }
 static double KVFactor(string kv){return kv=="f16"?64.0/34:kv=="q4_0"?18.0/34:1;}
 static double LayerShare(Options o){
  if(o.Tune.Layers<0)return -1;
  if(o.Tune.Layers==0)return 0;
  var fields=new Dictionary<string,int>();GgufContext.Read(o.FileName,fields);
  var blocks=fields.Where(p=>p.Key.EndsWith(".block_count")).Select(p=>p.Value).FirstOrDefault();
  return blocks>0?Math.Min(1.0,(double)o.Tune.Layers/blocks):-1;
 }
 double TunedCache(Options o){
  double size=CacheSizeFor(o.FileName,o.Context);
  return size<0?size:size*KVFactor(Arg(o.Tune.Apply(LaunchTemplate()),"-ctk"));
 }
 string TuneFile(string model,string group="tuning"){
  string id;using(var hash=System.Security.Cryptography.SHA256.Create())id=BitConverter.ToString(hash.ComputeHash(utf.GetBytes(CacheIdentity(model))),0,16).Replace("-","");
  return SettingFile(group+"\\"+id+".json");
 }
 Tuning ReadTuning(string file){
  if(String.IsNullOrEmpty(file)||!File.Exists(file))return new Tuning();
  try{
   string path=TuneFile(file);
   if(File.Exists(path)){var v=json.Deserialize<Tuning>(File.ReadAllText(path));v.Validate();return v;}
  }catch(Exception ex){Record("调优",ex.Message,true);}
  return new Tuning();
 }
 UserControl tuning;
 T TuneUI<T>(string id) where T:FrameworkElement{return (T)tuning.FindName(id);}
 bool fillingTune;
 readonly string[] tuneKeys={"Threads","Batch","Micro","Layers","Flash","KV"};
 void FillTune(Tuning t){
  fillingTune=true;
  try{
   var values=new[]{t.Threads.ToString(),t.Batch.ToString(),t.Micro.ToString(),t.Layers.ToString(),t.Flash,t.KV};
   for(int i=0;i<values.Length;i++){
    var c=TuneUI<ComboBox>(tuneKeys[i]);
    string val=values[i];
    if(val==""||val==(i==3?"-1":"0"))c.SelectedIndex=0;
    else{if(!c.Items.Contains(val))c.Items.Add(val);c.SelectedItem=val;}
   }
  }finally{fillingTune=false;}
 }
 void SetDraftTuning(Tuning t){
  draftTune=t;FillTune(t);DraftChanged();
 }
 void EditTuning(object sender,SelectionChangedEventArgs e){
  if(fillingTune)return;
  var a=tuneKeys.Select(k=>TuneUI<ComboBox>(k)).Select(c=>c.SelectedIndex<=0?"":c.SelectedItem.ToString()).ToArray();
  var t=new Tuning{Threads=Tokens(a[0]),Batch=Tokens(a[1]),Micro=Tokens(a[2]),Layers=a[3]==""?-1:int.Parse(a[3]),Flash=a[4],KV=a[5]};
  if(t.Flash=="off"){
   if(sender==TuneUI<ComboBox>("KV")&&t.KV!="f16")t.Flash="on";
   else t.KV="f16";
  }
  if(t.Batch>0&&t.Micro==0&&t.Batch<128)t.Micro=t.Batch;
  if(t.Batch>0&&t.Micro>t.Batch&&sender==TuneUI<ComboBox>("Batch"))t.Micro=t.Batch;
  SetDraftTuning(t);
 }
 UserControl OpenTuning(){
  if(tuning==null){
   tuning=PageView("Tune");SetupScenes();
   string[] choices={"配置默认 1 2 4 6 8 10 12 16 20 24 32 48 64","配置默认 64 128 256 512 1024 2048 4096","配置默认 32 64 128 256 512 1024","自动适配","配置默认 on auto off","配置默认 q8_0 q4_0 f16"};
   for(int i=0;i<tuneKeys.Length;i++){
    var c=TuneUI<ComboBox>(tuneKeys[i]);
    foreach(var item in choices[i].Split(' '))c.Items.Add(item);
    if(i==3){
     c.Items.Clear();c.Items.Add("自动适配");
     for(int layer=0;layer<=128;layer++)c.Items.Add(layer.ToString());
     c.Items.Add("999");
    }
    c.SelectionChanged+=EditTuning;
   }
   TuneUI<Button>("BackHome").Click+=(s,e)=>Navigate("Home");
   TuneUI<ListBox>("Goal").SelectionChanged+=(s,e)=>{if(Goal>=0){adviceDelay.Stop();Suggest();}};
   TuneUI<Button>("Suggest").Click+=(s,e)=>{adviceDelay.Stop();Suggest();};
   TuneUI<Button>("Defaults").Click+=(s,e)=>SetDraftTuning(new Tuning());
   TuneUI<Button>("UseAdvice").Click+=(s,e)=>{
    if(suggestion==null||!SameOptions(EditorOptions(),suggestedFor))return;
    var copy=suggestion;
    EditorContext.Text=Length(suggestedSize);SetDraftTuning(copy);
    SceneStatus("已填入推荐参数和上下文，可继续调整或保存。");
   };
  }
  EndEdit();if(!dirty)LoadEntry(launcherEntry);
  else{SceneStatus("已保留未保存的草稿。点击还原可重新读取配置。");adviceDelay.Stop();Suggest();}
  return tuning;
 }
 static readonly string[] goals={"极速","均衡","长上下文","低资源"};
 static readonly string[] rules={"优先生成速度，平手时选首字更快的配置","综合生成速度、首字延迟、窗口和资源占用","优先最大窗口，平手时选生成更快的配置","优先显存与内存合计最低的配置"};
 int Goal{get{return TuneUI<ListBox>("Goal").SelectedIndex;}}
 static BenchResult RankScores(List<BenchResult> rows,int mode){
  if(mode==0)return rows.OrderByDescending(x=>x.Speed).ThenBy(x=>x.First).First();
  if(mode==2)return rows.OrderByDescending(x=>x.Context).ThenByDescending(x=>x.Speed).First();
  if(mode==3)return rows.OrderBy(x=>x.Gpu+x.Ram).ThenByDescending(x=>x.Speed).First();
  double speed=rows.Max(x=>x.Speed),delay=rows.Min(x=>x.First)+1,mem=rows.Min(x=>x.Gpu+x.Ram),size=rows.Max(x=>x.Context);
  return rows.OrderByDescending(x=>2*x.Speed/speed+delay/(1+x.First)+mem/(x.Gpu+x.Ram)+Math.Log(x.Context,2)/Math.Log(size,2)).First();
 }
 // Current load affects eligibility for use, never the measured ranking.
 static string Metrics(BenchResult x){
  return String.Format("{0} · {1:0.0} tk/s · 首 token {2:0} ms · 显存 {3:0.00} GiB · 内存 {4:0.00} GiB",Length(x.Context),x.Speed,x.First,x.Gpu,x.Ram);
 }
 List<BenchResult> Candidates(Options o,string device,int limit,bool cpu,List<BenchResult> all){
  var rows=new List<BenchResult>();
  foreach(var x in all){
   if(x.Tune==null||x.Context>limit||ContextError(x.Context,limit)!=null||x.Speed<=0||x.First<0||x.Ram<=0||x.Gpu<0||
     (x.Gpu==0&&x.Tune.Layers!=0)||(cpu&&x.Tune.Layers!=0))continue;
   try{
    var probe=new Options{FileName=o.FileName,Heretic=o.Heretic,AdapterPath=o.AdapterPath,Context=x.Context,Tune=x.Tune};
    x.Tune.Apply(LaunchTemplate());
    if(x.Legacy){
     if(o.Heretic||o.AdapterPath!=null)continue;
    }else if(x.Key!=ResourceKey(probe,device))continue;
    rows.Add(x);
   }catch(Exception){continue;}
  }
  return rows.Any(x=>!x.Legacy)?rows.Where(x=>!x.Legacy).ToList():rows;
 }
 static string PlanText(int ctx,Tuning t){
  return String.Format("{0}  ·  KV {1}  ·  GPU {2}  ·  {3} 线程  ·  Batch {4} / {5}  ·  FA {6}",Length(ctx),t.KV,t.Layers<0?"自动适配":t.Layers==999?"全层":t.Layers+" 层",t.Threads,t.Batch,t.Micro,t.Flash);
 }

 Tuning suggestion;
 Options suggestedFor;
 int suggestedSize,suggestSeq;
 async void Suggest(){
  var o=EditorOptions();int seq=++suggestSeq,id=pid,limit=editorLimit>0?editorLimit:32768;
  var scene=editing==launcherEntry&&appliedScene==null&&!dirty?null:new Profile{Parameters=draftTune,Name=editing==launcherEntry?"当前配置":editing.Name};
  var apply=TuneUI<Button>("UseAdvice");var note=TuneUI<TextBlock>("Advice");
  suggestion=null;
  TuneUI<Button>("SaveAdvice").IsEnabled=apply.IsEnabled=false;
  if(!CanSelect(o.FileName)){note.Text="请选择本地模型。";return;}
  string problem=ContextError(o.Context,editorLimit);if(problem!=null){note.Text=problem;return;}
  note.Text="正在评估当前硬件余量…";
  try{
   var hw=new Performance.Sample();
   string extra=o.Heretic?adapter:o.AdapterPath;
   var size=await Task.Run(()=>{
    hw.Hardware();if(id!=0)engineMemory.Read(this,hw,id);
    return WeightSize(o.FileName)+(extra==null?0:WeightSize(extra));
   });
   if(seq!=suggestSeq||!SameOptions(o,EditorOptions()))return;
   if(hw.ram<=0||hw.vram<=0||id!=pid||(id!=0&&(hw.modelRam<0||hw.modelVram<0)))throw new Exception("无法确定硬件余量，请停止服务或稍后重试。");
   var budget=new ResourceBudget(hw,id!=0);
   double g=budget.GpuFree,r=budget.RamFree;
   bool game=scene!=null&&scene.Parameters.Layers==0;
   int mode=Goal;
   var all=CalibrationRows(o);
   var rows=Candidates(o,hw.device,limit,game,all);
   Func<int,Tuning,Options> config=(n,t)=>new Options{FileName=o.FileName,Heretic=o.Heretic,AdapterPath=o.AdapterPath,Context=n,Tune=t};
   Func<Options,Footprint> load=p=>Calibration(ResourceKey(p,hw.device),all)??budget.Estimate(size,TunedCache(p),LayerShare(p));
   string history="";
   if(rows.Count>0){
    var winner=RankScores(rows,mode);
    var loads=rows.ToDictionary(x=>x,x=>load(config(x.Context,x.Tune)));
    var groups=rows.GroupBy(x=>budget.Level(loads[x])).OrderBy(x=>x.Key).First();
    var best=RankScores(groups.ToList(),mode);
    history=goals[mode]+" · "+(winner.Legacy?"旧记录参考（设备及引擎未知）":"本机跑分")+" · 匹配 "+rows.Count+" 条 · "+rules[mode]+
     "\n历史首选  "+Metrics(winner)+"\n";
    if(rows.Count==1)history+="仅一条匹配记录，四种目标共用此结果。\n";
    else{
     var same=Enumerable.Range(0,goals.Length).Where(i=>i!=mode&&RankScores(rows,i)==winner).Select(i=>goals[i]).ToArray();
     if(same.Length>0)history+="与「"+String.Join("、",same)+"」选中同一条实测记录。\n";
    }
    if(groups.Key<2){
     suggestion=best.Tune;suggestedSize=best.Context;suggestedFor=o;
     if(best!=winner)history+="历史首选余量不足，改用 "+Metrics(best)+"\n";
     note.Text=history+"建议参数  "+PlanText(best.Context,best.Tune)+"\n"+budget.Summary(loads[best]);
     apply.IsEnabled=true;TuneUI<Button>("SaveAdvice").IsEnabled=!profileError;
     return;
    }
    history+=budget.Summary(loads[winner])+"。历史方案仅供参考。\n";
   }
   int measuredAt=o.Context;
   var peak=Calibration(ResourceKey(o,hw.device),all);
   if(peak==null){
    // Use a larger measured window only as a conservative reference for a shorter one.
    var probe=new Options{FileName=o.FileName,Heretic=o.Heretic,AdapterPath=o.AdapterPath,Tune=o.Tune};
    foreach(int n in levels.Where(x=>x>o.Context&&x<=limit)){
     probe.Context=n;
     peak=Calibration(ResourceKey(probe,hw.device),all);
     if(peak!=null){measuredAt=n;break;}
    }
   }
   var meta=new Dictionary<string,int>();
   GgufContext.Read(o.FileName,meta);
   int blocks=meta.Where(p=>p.Key.EndsWith(".block_count")).Select(p=>p.Value).FirstOrDefault();
   double kv=CacheSizeFor(o.FileName,o.Context);
   double per=kv<0?0:kv/o.Context;
   double cost=peak==null?size+1:Math.Max(0,peak.Gpu+peak.Ram-(measuredAt==o.Context?Math.Max(0,TunedCache(o)):0));

   int max=Math.Min(limit,scene==null?Math.Max(o.Context,32768):o.Context);
   if(mode==0)max=Math.Min(max,8192);
   if(mode==2)max=limit;
   if(mode==3)max=Math.Min(max,4096);
   if(measuredAt>o.Context)max=Math.Min(max,measuredAt);
   var sizes=levels.Concat(new[]{o.Context,max}).Where(n=>n<=max).Distinct().OrderByDescending(n=>n).ToArray();
   if(kv<0)sizes=sizes.Where(n=>n<=Math.Min(o.Context,8192)).ToArray();
   string precision=mode==3||scene!=null&&scene.Parameters.KV=="q4_0"?"q4_0":"q8_0";
   int ctx=0;
   foreach(int risk in new[]{0,1}){
    Func<int,string,bool> fits=(n,k)=>budget.Level(budget.Split(cost+n*per*KVFactor(k),game?0:-1))<=risk;
    ctx=sizes.FirstOrDefault(n=>fits(n,precision));
    if(kv>0&&precision!="q4_0"&&ctx<Math.Min(o.Context,8192)){
     int compact=sizes.FirstOrDefault(n=>fits(n,"q4_0"));
     if(compact>ctx){ctx=compact;precision="q4_0";}
    }
    if(ctx>0)break;
   }
   if(ctx==0){note.Text=history+"资源估算未找到合适档位。建议释放资源或选择更小的模型。";return;}
   double gpuRoom=g-2-ctx*per*KVFactor(precision);
   int layers=blocks>0&&size>0?(int)Math.Floor(blocks*Math.Min(1,Math.Max(0,gpuRoom/size))):-1;
   // Keep llama.cpp auto-fit for partial offload; MoE layer sizes vary substantially.
   suggestion=new Tuning{Threads=Math.Max(1,Math.Min(8,Environment.ProcessorCount/2)),Batch=g<4?128:256,Micro=g<4?64:128,Layers=layers==blocks&&blocks>0?999:-1,Flash="on",KV=precision};
   if(scene!=null){
    var basis=scene.Parameters;
    if(basis.Threads>0)suggestion.Threads=Math.Min(suggestion.Threads,basis.Threads);
    if(basis.Batch>0&&g>=4)suggestion.Batch=basis.Batch;
    if(basis.Micro>0&&g>=4)suggestion.Micro=Math.Min(basis.Micro,suggestion.Batch);
    if(game)suggestion.Layers=0;
   }
   suggestedSize=ctx;suggestedFor=o;
   if(mode==3){suggestion.Batch=Math.Min(128,suggestion.Batch);suggestion.Micro=Math.Min(64,suggestion.Micro);suggestion.Threads=Math.Min(4,suggestion.Threads);}
   var projected=load(config(ctx,suggestion));
   note.Text=history+"资源估算 · "+(rows.Count==0?"暂无匹配跑分 · ":"")+goals[mode]+"\n"+PlanText(ctx,suggestion)+"\n"+
    budget.Summary(projected,kv<0&&!projected.Benchmark&&projected.At==default(DateTime))+
    (precision=="q4_0"?"。低精度缓存可能影响质量。":"");
   if(budget.Level(projected)==2){suggestion=null;return;}
   apply.IsEnabled=true;TuneUI<Button>("SaveAdvice").IsEnabled=!profileError;
  }catch(Exception ex){if(seq==suggestSeq)note.Text=ex.Message;}
 }
}
