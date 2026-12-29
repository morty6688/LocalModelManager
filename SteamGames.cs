using System;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Collections.Generic;
using Microsoft.Win32;

// Read only local Steam metadata. Never start a game or execute launch arguments.
internal static class SteamGames {
 static readonly StringComparer IgnoreCase=StringComparer.OrdinalIgnoreCase;
 static string Root(){
  try{
   var path=Registry.GetValue(@"HKEY_CURRENT_USER\Software\Valve\Steam","SteamPath",null) as string;
   if(!String.IsNullOrEmpty(path))return path;
  }catch(UnauthorizedAccessException){}catch(System.Security.SecurityException){}catch(IOException){}
  return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86),"Steam");
 }
 static string[] Files(string dir,string filter){
  try{return Directory.GetFiles(dir,filter);}
  catch(IOException){}catch(UnauthorizedAccessException){}
  return new string[0];
 }
 static string Text(string path){
  try{
   if(new FileInfo(path).Length<4194304)return File.ReadAllText(path);
  }catch(IOException){}catch(UnauthorizedAccessException){}
  return "";
 }
 static string Value(string text,string key){
  return Regex.Match(text,"(?im)^\\s*\""+key+"\"\\s+\"([^\"]+)\"").Groups[1].Value;
 }
 static string Child(string dir,string relative){
  if(String.IsNullOrWhiteSpace(relative)||Path.IsPathRooted(relative))return null;
  string prefix=Path.GetFullPath(dir).TrimEnd('\\')+"\\";
  string path=Path.GetFullPath(Path.Combine(prefix,relative));
  return path.StartsWith(prefix,StringComparison.OrdinalIgnoreCase)?path:null;
 }
 sealed class Install {
  public string Name,Dir;
 }
 static Dictionary<int,Install> Installed(string root){
  var result=new Dictionary<int,Install>();
  var libraries=new HashSet<string>(IgnoreCase){root};
  var vdf=Text(Path.Combine(root,@"steamapps\libraryfolders.vdf"));
  foreach(Match m in Regex.Matches(vdf,"(?im)^\\s*\"path\"\\s+\"([^\"]+)\"")){
   string dir=m.Groups[1].Value.Replace(@"\\",@"\");
   if(Regex.IsMatch(dir,@"^[a-zA-Z]:[\\/]"))libraries.Add(dir);
  }
  foreach(string lib in libraries){
   string dir=Path.Combine(lib,"steamapps");
   foreach(string file in Files(dir,"appmanifest_*.acf")){
    try{
     var text=Text(file);
     int id,state;
     if(!int.TryParse(Value(text,"appid"),out id)||!int.TryParse(Value(text,"StateFlags"),out state)||(state&4)==0)continue;
     string path=Child(Path.Combine(dir,"common"),Value(text,"installdir"));
     if(Directory.Exists(path))result[id]=new Install{Name=Value(text,"name"),Dir=path};
    }catch(ArgumentException){}catch(IOException){}catch(NotSupportedException){}
   }
  }
  return result;
 }
 // Binary KeyValues in appinfo use a shared UTF-8 string table. Only keep
 // the application type and executable fields in config/launch/<entry>.
 sealed class Entry {
  public string Type;
  public List<string> Launch=new List<string>();
  public void Read(BinaryReader r,string[] keys,int depth,string parent){
   if(depth>32)throw new InvalidDataException();
   while(true){
    int tag=r.ReadByte();
    if(tag==8)return;
    int index=r.ReadInt32();
    if(index<0||index>=keys.Length)throw new InvalidDataException();
    string key=keys[index].ToLowerInvariant();
    if(tag==0)Read(r,keys,depth+1,parent+key+"/");
    else if(tag==1){
     long start=r.BaseStream.Position;
     while(r.ReadByte()!=0){}
     if(parent=="appinfo/common/"&&key=="type"||
        parent.StartsWith("appinfo/config/launch/",StringComparison.Ordinal)&&depth==4&&key=="executable"){
      int size=(int)(r.BaseStream.Position-start);
      r.BaseStream.Position=start;
      string value=Encoding.UTF8.GetString(r.ReadBytes(size),0,size-1);
      if(key=="type")Type=value;else Launch.Add(value);
     }
    }else if(tag==2||tag==3||tag==4||tag==6)r.ReadInt32();
    else if(tag==7||tag==10)r.ReadInt64();
    else throw new InvalidDataException();
   }
  }
 }
 static string MainFile(Install app,string exe){
  string file=Path.GetFileName(exe);
  if(!file.EndsWith(".exe",StringComparison.OrdinalIgnoreCase))return null;
  if(Regex.IsMatch(file,"(?i)soundtrack|redist|crashreport|unins|setup|diagnostic|anticheat"))return null;
  if(IgnoreCase.Equals(file,"steamshim.exe"))return Child(app.Dir,Path.GetFileName(app.Dir)+".exe");
  if(file.IndexOf("launcher",StringComparison.OrdinalIgnoreCase)>=0)return null;
  return Child(app.Dir,exe);
 }
 static void Add(Dictionary<string,string> found,Install app,BinaryReader reader,string[] keys,int size){
  if(size<=0||size>16777216)return;
  var e=new Entry();
  try{
   using(var r=new BinaryReader(new MemoryStream(reader.ReadBytes(size))))e.Read(r,keys,0,"");
   if(!IgnoreCase.Equals(e.Type,"Game")&&!IgnoreCase.Equals(e.Type,"Beta"))return;
   // Unreal's bootstrap executable can disappear between process polls.
   string[] shipping=Directory.GetDirectories(app.Dir)
    .Where(d=>!IgnoreCase.Equals(Path.GetFileName(d),"Engine"))
    .SelectMany(d=>Files(Path.Combine(d,@"Binaries\Win64"),"*-Win64-Shipping.exe")).Take(2).ToArray();
   if(shipping.Length==1){found[shipping[0]]=app.Name;return;}
   foreach(string value in e.Launch){
    string path=MainFile(app,value);
    if(File.Exists(path))found[path]=app.Name;
   }
  }catch(InvalidDataException){}catch(IOException){}catch(UnauthorizedAccessException){}catch(ArgumentException){}catch(NotSupportedException){}
 }
 static void ScanFile(string file,Dictionary<int,Install> installed,Dictionary<string,string> found){
  using(var stream=new FileStream(file,FileMode.Open,FileAccess.Read,FileShare.ReadWrite|FileShare.Delete))
  using(var r=new BinaryReader(stream)){
   int version=r.ReadInt32();r.ReadInt32();
   if(version==0x0756442a){
    // Shards: header, fixed-size index, key table, then entries with a 20-byte prefix.
    stream.Position=16;
    int count=r.ReadInt32(),bytes=r.ReadInt32();r.ReadInt32();int table=r.ReadInt32();
    if(count<1||count>100000||bytes!=80*count||table<1||table>16777216)return;
    long start=44+bytes+table;
    if(start>stream.Length)return;
    string[] keys=null;
    for(int i=0;i<count;i++){
     stream.Position=44+i*80;
     Install app;
     if(!installed.TryGetValue(r.ReadInt32(),out app))continue;
     int offset=r.ReadInt32(),length=r.ReadInt32();
     if(offset<0||length<=20||start+offset+length>stream.Length)continue;
     if(keys==null){stream.Position=44+bytes;keys=Encoding.UTF8.GetString(r.ReadBytes(table)).Split('\0');}
     stream.Position=start+offset+20;
     Add(found,app,r,keys,length-20);
    }
   }else if(version==0x07564429){
    long end=r.ReadInt64();
    if(end<16||end>stream.Length-4||stream.Length-end>33554432)return;
    stream.Position=end+4;
    var keys=Encoding.UTF8.GetString(r.ReadBytes((int)(stream.Length-stream.Position))).Split('\0');
    stream.Position=16;
    while(stream.Position+8<=end){
     int id=r.ReadInt32(),length=r.ReadInt32();
     if(id==0||length<=60||stream.Position+length>end)break;
     long next=stream.Position+length;
     Install app;
     if(installed.TryGetValue(id,out app)){stream.Position+=60;Add(found,app,r,keys,length-60);}
     stream.Position=next;
    }
   }
  }
 }
 public static Dictionary<string,string> Scan(string root=null){
  var found=new Dictionary<string,string>(IgnoreCase);
  root=root??Root();
  var installed=Installed(root);
  if(installed.Count==0)return found;
  string cache=Path.Combine(root,"appcache");
  var files=Files(Path.Combine(cache,"appinfo"),"appinfo_*.vdf");
  if(files.Length==0)files=Files(cache,"appinfo.vdf");
  foreach(string file in files){
   try{ScanFile(file,installed,found);}catch(IOException){}catch(UnauthorizedAccessException){}
  }
  return found;
 }
}
