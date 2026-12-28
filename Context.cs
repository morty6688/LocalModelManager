using System;
using System.IO;
using System.Text;
using System.Collections.Generic;
using System.Windows.Controls;

partial class Picker {
 // GGUF v2/v3 metadata. Only the first shard is needed; do not load tensor data.
 static class GgufContext {
  static readonly int[] widths={1,1,2,2,4,4,4,1,0,0,8,8,8};
  static int Count(BinaryReader r,int cap){
   ulong n=r.ReadUInt64();
   if(n>(ulong)cap)throw new InvalidDataException();
   return (int)n;
  }
  static string ReadString(BinaryReader r){
   int n=Count(r,4096);
   var b=r.ReadBytes(n);
   if(b.Length!=n)throw new EndOfStreamException();
   return Encoding.UTF8.GetString(b);
  }
  static void Skip(BinaryReader r,uint type,int count){
   if(type>=widths.Length||type==9)throw new InvalidDataException();
   if(type==8){
    if(count>500000)throw new InvalidDataException();
    for(int i=0;i<count;i++)Advance(r,Count(r,67108864));
   }else Advance(r,(long)count*widths[type]);
  }
  static void Advance(BinaryReader r,long bytes){
   var stream=r.BaseStream;
   if(bytes>Math.Min(stream.Length,67108864L)-stream.Position)throw new InvalidDataException();
   if(bytes<=256)r.ReadBytes((int)bytes);
   else stream.Seek(bytes,SeekOrigin.Current);
  }
  public static int Read(string file,Dictionary<string,int> fields=null){
   try{
    using(var r=new BinaryReader(File.OpenRead(file))){
     if(r.ReadUInt32()!=0x46554747)return 0;
     uint version=r.ReadUInt32();
     if(version!=2&&version!=3)return 0;
     r.ReadUInt64();
     int count=Count(r,65536);
     string key=null;
     var found=new Dictionary<string,int>();
     for(int i=0;i<count;i++){
      string name=ReadString(r);
      if(fields!=null&&name.StartsWith("tokenizer.",StringComparison.Ordinal))break;
      uint type=r.ReadUInt32();
      if(name=="general.architecture"&&type==8)key=ReadString(r)+".context_length";
      else if((fields!=null||name.EndsWith(".context_length",StringComparison.Ordinal))&&(type==4||type==5||type==10||type==11)){
       ulong n=type<10?r.ReadUInt32():r.ReadUInt64();
       if(n>0&&n<=int.MaxValue){found[name]=(int)n;if(fields!=null)fields[name]=(int)n;}
      }else if(type==9){
       uint element=r.ReadUInt32();
       Skip(r,element,Count(r,67108864));
      }else Skip(r,type,1);
      int result;
      if(fields==null&&key!=null&&found.TryGetValue(key,out result))return result;
     }
    }
   }catch(IOException){}catch(UnauthorizedAccessException){}catch(InvalidDataException){}
   return 0;
  }
 }
 const int UnknownMax=1048576;
 static SortedSet<int> CommonContexts(int limit,int current){
  var choices=new SortedSet<int>();
  int cap=limit>0?limit:32768;
  for(int n=4096;n<=1048576&&n<=cap;n*=2)choices.Add(n);
  if(limit>=512)choices.Add(limit);
  if(ContextError(current,limit)==null)choices.Add(current);
  return choices;
 }
 static readonly int[] levels={512,1024,2048,4096,8192,12288,16384,24576,32768,49152,65536,98304,131072,196608,262144,393216,524288,786432,1048576,1572864,2097152};
 readonly Dictionary<string,int> remembered=new Dictionary<string,int>(StringComparer.OrdinalIgnoreCase);
 string contextFile;
 int contextLimit;
 static string Length(int n){
  if(n>0&&n%1048576==0)return (n/1048576)+"M";
  return n>0&&n%1024==0?(n/1024)+"K":n.ToString();
 }
 static int Tokens(string value){
  string t=(value??"").Trim().ToUpperInvariant();
  int unit=t.EndsWith("M")?1048576:t.EndsWith("K")?1024:1;
  if(unit>1)t=t.Substring(0,t.Length-1).Trim();
  int n;
  return int.TryParse(t,out n)&&n>0&&n<=int.MaxValue/unit?n*unit:0;
 }
 static string ContextError(int value,int limit){
  if(value<512)return "上下文至少为 512 个 token。可输入整数、32K 或 1M。";
  if(limit>0&&value>limit)return "超过该模型的 GGUF 标称上限 "+Length(limit)+"（"+limit.ToString("N0")+" token）。";
  if(limit==0&&value>UnknownMax)return "无法识别模型上限，手动输入最多支持 1M。";
  return null;
 }
 void SyncContext(bool reset=false){
  var item=weights.SelectedItem as Weight;
  string file=item==null?null:item.FileName;
  if(!reset&&SamePath.Equals(file,contextFile))return;
  bool prior=loading;loading=true;
  try{
   contextFile=file;
   contextLimit=file==null?0:GgufContext.Read(file);
   context.Items.Clear();
   context.IsEnabled=file!=null;
   var badge=Text("ContextCap");
   badge.Text=file==null?"":contextLimit==0?"上限未知":"上限 "+Length(contextLimit);
   string tip=contextLimit==0?"未读到模型上下文上限。预设到 32K，手动输入请核对模型说明。":
    "GGUF 标称上限 "+contextLimit.ToString("N0")+" token。实际可用长度取决于内存和显存。";
   context.ToolTip=badge.ToolTip=tip+"\n可输入整数、K 或 M，1M = 1,048,576。";
   if(file==null){context.Text="";return;}
   int max=contextLimit==0?32768:contextLimit;
   int previous;
   if(SamePath.Equals(file,saved.FileName))previous=saved.Context;
   else if(!remembered.TryGetValue(file,out previous))previous=32768;
   if(previous<512||previous>(contextLimit==0?UnknownMax:max))previous=Math.Min(32768,max);
   foreach(int n in CommonContexts(contextLimit,previous))context.Items.Add(Length(n));
   context.Text=Length(previous);
  }finally{loading=prior;}
 }
 void RelocateContexts(Func<string,string> moved){
  var stored=new Dictionary<string,int>(remembered);
  remembered.Clear();
  foreach(var kv in stored)remembered[moved(kv.Key)]=kv.Value;
  contextFile=moved(contextFile);
 }
}

