using System.Management;
using System;
using System.Diagnostics;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading.Tasks;
using System.Web.Script.Serialization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;
using Map=System.Collections.Generic.Dictionary<string,object>;

partial class Picker {
 Performance performance;
 readonly Performance.EngineMemory engineMemory=new Performance.EngineMemory();
 class Performance {
  [StructLayout(LayoutKind.Sequential)]
  struct Memory {public uint size,load;public ulong total,available,page,freePage,virt,freeVirt,extended;}
  [DllImport("kernel32.dll")] static extern bool GlobalMemoryStatusEx(ref Memory memory);
  [StructLayout(LayoutKind.Sequential)] struct GpuMemory {public ulong total,free,used;}
  [StructLayout(LayoutKind.Sequential)] struct Usage {public uint gpu,memory;}
  [StructLayout(LayoutKind.Sequential)] struct GpuMemoryV2 {public uint version; public ulong total,reserved,free,used;}
  [DefaultDllImportSearchPaths(DllImportSearchPath.System32),DllImport(Nv)] static extern int nvmlDeviceGetMemoryInfo_v2(IntPtr device,ref GpuMemoryV2 info);
  const string Nv="nvml.dll";
  [DefaultDllImportSearchPaths(DllImportSearchPath.System32),DllImport(Nv)] static extern int nvmlInit_v2();
  [DefaultDllImportSearchPaths(DllImportSearchPath.System32),DllImport(Nv)] static extern int nvmlShutdown();
  [DefaultDllImportSearchPaths(DllImportSearchPath.System32),DllImport(Nv)] static extern int nvmlDeviceGetHandleByIndex_v2(uint index,out IntPtr device);
  [DefaultDllImportSearchPaths(DllImportSearchPath.System32),DllImport(Nv)] static extern int nvmlDeviceGetName(IntPtr device,StringBuilder name,uint size);
  [DefaultDllImportSearchPaths(DllImportSearchPath.System32),DllImport(Nv)] static extern int nvmlDeviceGetMemoryInfo(IntPtr device,out GpuMemory info);
  [DefaultDllImportSearchPaths(DllImportSearchPath.System32),DllImport(Nv)] static extern int nvmlDeviceGetUtilizationRates(IntPtr device,out Usage usage);
  [DefaultDllImportSearchPaths(DllImportSearchPath.System32),DllImport(Nv)] static extern int nvmlDeviceGetTemperature(IntPtr device,uint sensor,out uint temp);
  const double GiB=1073741824.0;
  // Match the NVML card to Windows GPU process counters, excluding the iGPU.
  [StructLayout(LayoutKind.Sequential,CharSet=CharSet.Unicode)]
  struct AdapterDesc {
   [MarshalAs(UnmanagedType.ByValTStr,SizeConst=128)] public string name;
   public uint vendor,device,subsystem,revision;
   public UIntPtr video,system,shared;
   public uint low,high;
  }
  [ComImport,Guid("7b7166ec-21c7-44ae-b21a-c9ae321ae369"),InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
  interface IFactory {
   void SetPrivateData(); void SetPrivateDataInterface(); void GetPrivateData(); void GetParent();
   [PreserveSig] int EnumAdapters(uint index,out IAdapter adapter);
  }
  [ComImport,Guid("2411e7e1-12ac-4ccf-bd14-9798e8534dc0"),InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
  interface IAdapter {
   void SetPrivateData(); void SetPrivateDataInterface(); void GetPrivateData(); void GetParent(); void EnumOutputs();
   [PreserveSig] int GetDesc(out AdapterDesc desc);
  }
  [DefaultDllImportSearchPaths(DllImportSearchPath.System32),DllImport("dxgi.dll")]
  static extern int CreateDXGIFactory(ref Guid iid,out IFactory factory);
  static string[] AdapterKeys(string name){
   var iid=typeof(IFactory).GUID;
   IFactory factory;
   if(CreateDXGIFactory(ref iid,out factory)!=0)return null;
   var result=new List<string>();
   try{
    IAdapter adapter;
    for(uint i=0;factory.EnumAdapters(i,out adapter)==0;i++){
     try{
      AdapterDesc desc;
      if(adapter.GetDesc(out desc)!=0||desc.vendor!=0x10de||desc.name.Trim()!=name.Trim())continue;
      // Hybrid drivers can expose multiple LUIDs for the same GPU.
      result.Add("luid_0x"+desc.high.ToString("x8")+"_0x"+desc.low.ToString("x8")+"_phys_0");
     }finally{Marshal.ReleaseComObject(adapter);}
    }
   }finally{Marshal.ReleaseComObject(factory);}
   return result.ToArray();
  }
  public sealed class EngineMemory {
   string adapterName; string[] adapterKeys;
   double Dedicated(int pid,string name){
    try{
     if(adapterName!=name||adapterKeys==null){adapterKeys=AdapterKeys(name);adapterName=name;}
     if(adapterKeys==null)return -1;
     var instances=new HashSet<string>(adapterKeys.Select(k=>"pid_"+pid+"_"+k),StringComparer.OrdinalIgnoreCase);
     var bucket=new PerformanceCounterCategory("GPU Process Memory").ReadCategory()["Dedicated Usage"];
     double found=-1;
     foreach(InstanceData item in bucket.Values)
      if(instances.Contains(item.InstanceName)){
       if(found>=0)return -1;
       found=item.RawValue/GiB;
      }
     return found;
    }catch(Exception){/* Windows counters may be disabled. Keep overall metrics available. */}
    return -1;
   }
   public bool Read(Picker owner,Sample sample,int pid){
    try{
     using(var p=Process.GetProcessById(pid)){
      if(!owner.IsEngine(p.MainModule.FileName))return false;
      sample.modelRam=p.WorkingSet64/GiB;
      if(sample.vram>0)lock(this)sample.modelVram=Dedicated(pid,sample.device);
      sample.process=sample.modelRam.ToString("0.00")+" GiB";
      return true;
     }
    }catch(Exception){return false;}
   }
  }
  public class Sample {
   public string fileUsage="—",commit="—";
   public double pageTime,pagesIn,pagesOut;
   public double modelRam=-1,modelVram=-1,reserved;
   public string device="未检测到 NVIDIA 数据",load="—",temp="—",process="—";
   public double ram,available,vram,vused,stamp,seconds,tokens,input,inputSeconds,active,queue,decoded=-1;
   public double completedRate;
   public bool metrics,hasActivity;
   public int id,task=-1;
   public void Hardware(){
    var mem=new Memory();mem.size=(uint)Marshal.SizeOf(mem);
    if(GlobalMemoryStatusEx(ref mem)){ram=mem.total/GiB;available=mem.available/GiB;}
    try{
     if(nvmlInit_v2()!=0)return;
     try{
      IntPtr gpu;if(nvmlDeviceGetHandleByIndex_v2(0,out gpu)!=0)return;
      var name=new StringBuilder(128);
      device=nvmlDeviceGetName(gpu,name,128)==0?name.ToString():"NVIDIA GPU 0";
      // NVML v1 includes driver-reserved pages in used memory.
      var v2=new GpuMemoryV2();
      v2.version=(2u<<24)|(uint)Marshal.SizeOf(v2);
      try{
       if(nvmlDeviceGetMemoryInfo_v2(gpu,ref v2)==0){vram=v2.total/GiB;vused=v2.used/GiB;reserved=v2.reserved/GiB;}
      }catch(EntryPointNotFoundException){}
      GpuMemory info;
      if(vram==0&&nvmlDeviceGetMemoryInfo(gpu,out info)==0){vram=info.total/GiB;vused=info.used/GiB;}
      Usage usage;if(nvmlDeviceGetUtilizationRates(gpu,out usage)==0)load=usage.gpu+"%";
      uint t;if(nvmlDeviceGetTemperature(gpu,0,out t)==0)temp=t+" °C";
     }finally{nvmlShutdown();}
    }catch(DllNotFoundException){}catch(EntryPointNotFoundException){}catch(BadImageFormatException){}
   }
   public void ReadCounters(string text){
    var values=new Dictionary<string,double>();
    foreach(string line in text.Split('\n')){
     if(!line.StartsWith("llamacpp:",StringComparison.Ordinal))continue;
     int pos=line.IndexOf(' ');double n;
     if(pos>9&&double.TryParse(line.Substring(pos+1),NumberStyles.Float,CultureInfo.InvariantCulture,out n)&&!double.IsInfinity(n)&&!double.IsNaN(n))
      values[line.Substring(9,pos-9)]=n;
    }
    values.TryGetValue("predicted_tokens_seconds",out completedRate);
    values.TryGetValue("prompt_tokens_total",out input);
    values.TryGetValue("prompt_seconds_total",out inputSeconds);
    hasActivity=values.ContainsKey("requests_processing")&&values.ContainsKey("requests_deferred")&&values.ContainsKey("prompt_tokens_total");
    values.TryGetValue("requests_processing",out active);
    values.TryGetValue("requests_deferred",out queue);
    metrics=values.TryGetValue("tokens_predicted_total",out tokens)&&values.TryGetValue("tokens_predicted_seconds_total",out seconds);
   }
   public void ReadSlot(string text){
    var slots=new JavaScriptSerializer().Deserialize<List<Map>>(text);
    foreach(var slot in slots){
     if(!slot.ContainsKey("id_task")||!slot.ContainsKey("next_token"))continue;
     var data=slot["next_token"];
     var list=data as System.Collections.IList;
     var next=(list!=null&&list.Count>0?list[0]:data) as Map;
     if(next==null||!next.ContainsKey("n_decoded"))continue;
     task=Convert.ToInt32(slot["id_task"]);decoded=Convert.ToDouble(next["n_decoded"]);break;
    }
   }
  }
  readonly Picker host;
  public readonly UserControl view;
  readonly Stopwatch clock=Stopwatch.StartNew();
  readonly DispatcherTimer timer=new DispatcherTimer{Interval=TimeSpan.FromSeconds(1)};
  readonly List<Point> points=new List<Point>();
  bool sampling;
  Sample last;
  double recent;
  T Find<T>(string key) where T:FrameworkElement{return (T)view.FindName(key);}
  void Label(string key,string value){Find<TextBlock>(key).Text=value;}
  volatile bool showCommit,showPaging,showFile;
  public void UpdateRequest(){
   Find<FrameworkElement>("RequestCard").Visibility=host.FieldVisibility("Request");
   Label("RequestSummary",host.latestRequest??"等待内置聊天完成一次请求…");
  }
  public void UpdateFields(){
   UpdateRequest();
   foreach(string key in new[]{"PageFile","Commit","Paging"})
    Find<StackPanel>("Panel"+key).Visibility=host.FieldVisibility(key);
   showCommit=host.VisibleField("Commit");showPaging=host.VisibleField("Paging");showFile=host.VisibleField("PageFile");
   Find<FrameworkElement>("MemoryDetails").Visibility=showFile||showCommit||showPaging?Visibility.Visible:Visibility.Collapsed;
  }
  double nextFileCheck;
  string fileUsage="—";
  static string Pair(double used,double limit){
   return used.ToString("0.00")+" / "+limit.ToString("0.0")+" GiB";
  }
  void ReadPaging(Sample sample){
   if(showFile&&clock.Elapsed.TotalSeconds>=nextFileCheck){
    nextFileCheck=clock.Elapsed.TotalSeconds+5;
    try{
     double allocated=0,used=0;
     using(var query=new ManagementObjectSearcher("SELECT AllocatedBaseSize,CurrentUsage FROM Win32_PageFileUsage"))
     using(var rows=query.Get())foreach(ManagementObject row in rows)using(row){
      allocated+=Convert.ToDouble(row["AllocatedBaseSize"]);used+=Convert.ToDouble(row["CurrentUsage"]);
     }
     fileUsage=allocated>0?Pair(used/1024,allocated/1024):"未启用";
    }catch(Exception){fileUsage="不可用";}
   }
   sample.fileUsage=fileUsage;
   if(!showCommit&&!showPaging)return;
   ReadMemoryCounters(sample);
  }
  public static void ReadMemoryCounters(Sample sample){
   try{
    using(var query=new ManagementObjectSearcher("SELECT CommittedBytes,CommitLimit,PagesInputPersec,PagesOutputPersec,Timestamp_Sys100NS FROM Win32_PerfRawData_PerfOS_Memory"))
    using(var rows=query.Get())foreach(ManagementObject row in rows)using(row){
     sample.commit=Pair(Convert.ToDouble(row["CommittedBytes"])/GiB,Convert.ToDouble(row["CommitLimit"])/GiB);
     sample.pagesIn=Convert.ToDouble(row["PagesInputPersec"]);
     sample.pagesOut=Convert.ToDouble(row["PagesOutputPersec"]);
     sample.pageTime=Convert.ToDouble(row["Timestamp_Sys100NS"])/1e7;
     break;
    }
   }catch(Exception){sample.commit="不可用";}
  }
  static string PagingRate(Sample now,Sample previous){
   if(previous==null||previous.pageTime<=0)return "—";
   double dt=now.pageTime-previous.pageTime;
   if(dt<=0||dt>5||now.pagesIn<previous.pagesIn||now.pagesOut<previous.pagesOut)return "—";
   return "入 "+((now.pagesIn-previous.pagesIn)/dt).ToString("N0")+"   出 "+((now.pagesOut-previous.pagesOut)/dt).ToString("N0");
  }
  public Performance(Picker owner){
   host=owner;view=PageView("Performance");UpdateFields();
   Label("PressureNote",host.pressureMessage);
   Find<TextBlock>("PressureNote").Visibility=host.pressureMessage==""?Visibility.Collapsed:Visibility.Visible;
   view.SizeChanged+=(s,e)=>{
    bool compact=view.ActualWidth<690;
    // Reserve vertical space for the plot even with all three memory metrics visible.
    bool low=view.ActualHeight<730;
    double side=compact?12:28;
    Find<Grid>("MetricsGrid").Margin=new Thickness(side,low?10:20,side,low?9:22);
    Find<DockPanel>("DeviceRow").Margin=low?new Thickness(0,2,0,8):new Thickness(0,6,0,16);
    var cards=Find<Panel>("SummaryCards");
    cards.Margin=new Thickness(-6,0,-6,low?8:13);
    var padding=new Thickness(compact?12:17,low?8:14,compact?12:17,low?8:14);
    foreach(Border card in cards.Children)card.Padding=padding;
    var stats=Find<Border>("StatsCard");
    stats.Padding=Find<Border>("ChartCard").Padding=padding;
    stats.Margin=low?new Thickness(0,8,0,5):new Thickness(0,13,0,9);
    Find<Grid>("PlotArea").Margin=low?new Thickness(0,4,0,2):new Thickness(0,14,0,9);
    var rows=Find<Panel>("StatsRows");
    var gap=new Thickness(0,low?5:12,0,0);
    for(int i=4;i<rows.Children.Count;i++)((FrameworkElement)rows.Children[i]).Margin=gap;
    Find<Panel>("MemoryDetails").Margin=gap;
    foreach(string id in new[]{"Vram","Ram","Speed"})Find<TextBlock>(id).FontSize=compact?21:29;
    foreach(string id in new[]{"PageFile","Commit","Paging"})Find<TextBlock>(id).FontSize=compact?14:16;
   };
   timer.Tick+=(s,e)=>Tick();
   view.IsVisibleChanged+=(s,e)=>{
    if(view.IsVisible){timer.Start();Tick();}else timer.Stop();
   };
   owner.w.Closed+=(s,e)=>timer.Stop();
   Find<Canvas>("Chart").SizeChanged+=(s,e)=>Draw();
  }
  Sample Collect(int pid){
   var sample=new Sample{id=pid};
   sample.Hardware();
   ReadPaging(sample);
   if(pid!=0&&host.engineMemory.Read(host,sample,pid)){
    try{
     sample.ReadCounters(host.Get("metrics"));
     if(sample.active>0)sample.ReadSlot(host.Get("slots"));
    }catch(Exception){/* A starting, stopped or older server can lack these endpoints. */}
   }
   sample.stamp=clock.Elapsed.TotalSeconds;
   return sample;
  }
  async void Tick(){
   if(sampling||!view.IsVisible||host.w.WindowState==WindowState.Minimized)return;
   sampling=true;
   try{
    int pid=host.pid;
    var current=await Task.Run(()=>Collect(pid));
    if(pid==host.pid&&view.IsVisible)Render(current);
   }catch(Exception){Label("LastUpdate","采样失败，正在重试");}
   finally{sampling=false;}
  }
  void Capacity(string key,double used,double total,double model,double reserved,bool running){
   double percent=total>0?Math.Max(0,Math.Min(100,used/total*100)):0;
   Label(key,total>0?used.ToString("0.00"):"—");
   Label(key+"Total",total>0?"/ "+total.ToString("0.0")+" GiB":"不可用");
   Label(key+"Percent",total>0?percent.ToString("0")+"%":"—");
   var bar=Find<Grid>(key+"Bar");
   var card=Find<Border>(key+"Card");
   if(!running)model=0;
   double part=Math.Max(0,Math.Min(model,used));
   double free=Math.Max(0,total-used-reserved);
   double[] sizes={part,used-part,reserved,total>0?free:1};
   for(int i=0;i<sizes.Length;i++)bar.ColumnDefinitions[i].Width=new GridLength(sizes[i],GridUnitType.Star);
   Label(key+"Model","推理进程  "+(!running?"未启动":model<0?"暂不可用":model.ToString("0.00")+" GiB"));
   var hint=card.ToolTip as CapacityHint;
   if(hint==null)card.ToolTip=hint=new CapacityHint(bar);
   hint.Update(key=="Ram"?"物理内存":"独立显存",total,used,model,part,reserved,free,running);
  }
  // Keep the popup and its swatches alive between samples.
  sealed class CapacityHint : StackPanel {
   readonly TextBlock title=new TextBlock{FontWeight=FontWeights.SemiBold,Margin=new Thickness(0,0,0,5)};
   readonly DockPanel[] rows=new DockPanel[4];
   readonly TextBlock[] names=new TextBlock[4],values=new TextBlock[4];
   public CapacityHint(Grid bar){
    Margin=new Thickness(7,5,7,5);
    TextBlock.SetFontSize(this,14);
    Children.Add(title);
    for(int i=0;i<rows.Length;i++){
     var row=rows[i]=new DockPanel{Margin=new Thickness(0,3,0,3)};
     var color=i==3?bar.Background:((Border)bar.Children[i]).Background;
     row.Children.Add(new Border{Width=12,Height=12,CornerRadius=new CornerRadius(3),
      VerticalAlignment=VerticalAlignment.Center,Margin=new Thickness(0,0,8,0),Background=color,
      BorderBrush=Brushes.LightSlateGray,BorderThickness=new Thickness(i==3?1:0)});
     row.Children.Add(names[i]=new TextBlock{MinWidth=84});
     row.Children.Add(values[i]=new TextBlock{TextAlignment=TextAlignment.Right,MinWidth=145});
     Children.Add(row);
    }
   }
   public void Update(string name,double total,double used,double model,double part,double reserved,double free,bool running){
    title.Text=total<=0?"暂时无法读取容量":name+"   "+total.ToString("0.00")+" GiB";
    for(int i=0;i<rows.Length;i++)rows[i].Visibility=total>0&&(i!=2||reserved>0)?Visibility.Visible:Visibility.Collapsed;
    if(total<=0)return;
    Func<double,string> size=n=>n.ToString("0.00")+" GiB   ("+(n/total).ToString("0.0%")+")";
    names[0].Text="推理进程";
    values[0].Text=!running?"未启动":model<0?"无法读取":size(model);
    names[1].Text=model<0?"整体已用":"其他占用";
    values[1].Text=model>used?"进程与系统采样存在差异":size(used-part);
    names[2].Text="驱动预留";
    values[2].Text=size(reserved);
    names[3].Text="可用空间";
    values[3].Text=size(free);
   }
  }
  static string Rate(double count,double seconds){return seconds>0?(count/seconds).ToString("0.00"):"—";}
  void Render(Sample s){
   Label("LastUpdate","每秒刷新  ·  "+DateTime.Now.ToString("HH:mm:ss"));
   Label("Device",s.device);Label("GpuLoad",s.load);Label("Temp",s.temp);Label("WorkingSet",s.process);
   Label("PageFile",s.fileUsage);Label("Commit",s.commit);Label("Paging",PagingRate(s,last));
   Label("Available",s.ram>0?s.available.ToString("0.00")+" GiB":"—");
   Capacity("Ram",s.ram-s.available,s.ram,s.modelRam,0,s.id>0);Capacity("Vram",s.vused,s.vram,s.modelVram,s.reserved,s.id>0);
   Label("Service",s.id==0?"推理服务未启动":host.runningOptions==null||s.id!=host.pid?"正在读取模型…":Short(host.runningOptions.FileName)+"   ·   "+Length(host.runningOptions.Context)+" 上下文");
   Label("Prompt",Rate(s.input,s.inputSeconds));Label("Mean",Rate(s.tokens,s.seconds));
   Label("Generated",s.metrics?s.tokens.ToString("N0"):"—");Label("Queue",s.metrics?s.active+" / "+s.queue:"—");
   if(last==null||s.id!=last.id||s.tokens<last.tokens){last=null;recent=0;points.Clear();}
   double speed=0;
   string note="等待首次生成",value="—";
   if(!s.metrics)note=s.id==0?"服务未启动":"统计不可用，请检查服务";
   else{
    double interval=last==null?0:s.stamp-last.stamp;
    if(last!=null&&last.metrics&&s.tokens>last.tokens&&s.seconds>last.seconds){
     recent=s.completedRate>0?s.completedRate:(s.tokens-last.tokens)/(s.seconds-last.seconds);
     speed=recent;
    }
    if(s.active>0){
     note=s.decoded==0?"正在处理输入":"正在采样…";
     if(last!=null&&s.task>=0&&s.task==last.task&&last.decoded>0&&s.decoded>0&&s.decoded>=last.decoded&&interval>0&&interval<3){
      speed=(s.decoded-last.decoded)/interval;
      value=speed.ToString("0.00");note="实时估算  ·  已生成 "+s.decoded+" token";
     }
    }else if(recent>0){value=recent.ToString("0.00");note="最近完成的生成均速";}
    else if(s.seconds>0){value=Rate(s.tokens,s.seconds);note="本次服务平均速度";}
   }
   Label("Speed",value);Label("SpeedNote",note);
   if(last!=null&&s.stamp-last.stamp>3)points.Clear();
   points.Add(new Point(s.stamp,speed));
   points.RemoveAll(p=>p.X<s.stamp-60);
   bool empty=points.All(p=>p.Y==0);
   Label("EmptyChart",empty?(s.metrics?"生成时将在这里显示速度曲线":s.id==0?"启动服务并发送消息后显示曲线":"等待服务统计接口"):"");
   Find<TextBlock>("EmptyChart").Visibility=empty?Visibility.Visible:Visibility.Collapsed;
   last=s;Draw();
  }
  void Draw(){
   var area=Find<Canvas>("Chart");double width=area.ActualWidth,height=area.ActualHeight;
   if(points.Count==0||width<1||height<1)return;
   double top=Math.Max(10,Math.Ceiling(points.Max(p=>p.Y)/10)*10);
   Label("Ceiling",top.ToString("0"));Label("Middle",(top/2).ToString("0"));
   double start=points[points.Count-1].X-60;
   var xy=points.Select(p=>new Point(width*(p.X-start)/60,(height-2)*(1-p.Y/top)+1)).ToArray();
   foreach(bool fill in new[]{false,true}){
    var geometry=new StreamGeometry();
    using(var g=geometry.Open()){
     g.BeginFigure(xy[0],fill,fill);
     g.PolyLineTo(xy,true,false);
     if(fill){g.LineTo(new Point(width,height),false,false);g.LineTo(new Point(xy[0].X,height),false,false);}
    }
    geometry.Freeze();
    Find<System.Windows.Shapes.Path>(fill?"Shade":"Trace").Data=geometry;
   }
  }
 }
}

