using System;
using System.IO;
using System.Linq;
using System.Text;
using System.Diagnostics;
using System.Collections.Generic;
using System.Text.RegularExpressions;
using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Markup;

partial class Picker {
 static readonly StringComparer SamePath=StringComparer.OrdinalIgnoreCase;
 static readonly Regex temporary=new Regex(@"\.gguf\.[a-f0-9]{64}\.part(?:\.bad-\d+)?$",RegexOptions.IgnoreCase);
 class LocalEntry {
  public string Key,Stamp;
  public string[] Paths;
  public bool Protected,Ready,Unfinished;
  public string Title{get;set;}
  public string Kind{get;set;}
  public long Bytes{get;set;}
  public int Count{get{return Paths.Length;}}
  public string Size{get{return Bytes==0?"0 B":Bytes<1048576?(Bytes/1024.0).ToString("0.#")+" KiB":Format(Bytes);}}
  public string Status{get;set;}
 }
 static bool CanSelect(string path){
  if(String.IsNullOrEmpty(path)||!File.Exists(path)||Auxiliary(path))return false;
  try{return File.Exists(First(path,true));}catch{return false;}
 }
 readonly List<string> destinations=new List<string>();
 string ModelsRoot{get{return destinations.Last();}}
 string LegacyRoot{get{return Absolute("models");}}
 [DllImport("shell32.dll",ExactSpelling=true)]
 static extern int SHGetKnownFolderPath(ref Guid id,uint flags,IntPtr token,out IntPtr result);
 static string WindowsDownloads(){
  var id=new Guid("374DE290-123F-4565-9164-39C4925E467B");
  IntPtr result;
  int hr=SHGetKnownFolderPath(ref id,0x4000,IntPtr.Zero,out result);
  try{
   if(hr>=0&&result!=IntPtr.Zero)return Marshal.PtrToStringUni(result).TrimEnd('\\');
   return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),"Downloads");
  }finally{Marshal.FreeCoTaskMem(result);}
 }
 string DirectorySettings{get{return SettingFile("download-folders.json");}}
 string FreeSpace{
  get{try{return Format(new DriveInfo(Path.GetPathRoot(ModelsRoot)).AvailableFreeSpace);}catch{return "不可用";}}
 }
 static string NormalizeFolder(string value){
  value=value.Trim().Trim('"').Replace('/','\\');
  if(!Regex.IsMatch(value,@"^[a-zA-Z]:\\")||value.IndexOf(':',2)>=0)
   throw new Exception("请输入本地绝对路径，例如 D:\\AI\\Models。");
  var path=Path.GetFullPath(value).TrimEnd('\\');
  if(path.Length<3)throw new Exception("请选择专用文件夹，不能直接使用盘符根目录。");
  return path;
 }
 void LoadDestinations(){
  destinations.Add(LegacyRoot);
  string[] savedFolders=null;
  try{
   if(File.Exists(DirectorySettings))savedFolders=json.Deserialize<string[]>(File.ReadAllText(DirectorySettings));
   if(savedFolders!=null)foreach(var dir in savedFolders){
    if(String.IsNullOrWhiteSpace(dir))continue;
    string path=NormalizeFolder(dir);
    destinations.RemoveAll(x=>SamePath.Equals(x,path));
    destinations.Add(path);
   }
  }catch{savedFolders=null;}
  if(savedFolders==null||String.IsNullOrWhiteSpace(savedFolders.LastOrDefault())){
   string downloads=WindowsDownloads();
   destinations.RemoveAll(x=>SamePath.Equals(x,downloads));
   destinations.Add(downloads);
  }
 }
 string[] FolderHistory(string path){
  var next=destinations.Where(x=>!SamePath.Equals(x,path)).Concat(new[]{path}).ToArray();
  return SamePath.Equals(path,WindowsDownloads())?next.Concat(new[]{""}).ToArray():next;
 }
 void SetDestination(string value){
  string path=NormalizeFolder(value);
  Directory.CreateDirectory(path);
  if((File.GetAttributes(path)&FileAttributes.ReparsePoint)!=0)throw new Exception("请选择实际文件夹，不能使用目录链接。");
  using(var probe=new FileStream(Path.Combine(path,Path.GetRandomFileName()),FileMode.CreateNew,FileAccess.Write,FileShare.None,1,FileOptions.DeleteOnClose)){}
  string tmp=DirectorySettings+"."+Guid.NewGuid().ToString("N");
  try{
   // A trailing blank follows the system folder even after Windows redirects it.
   var stored=FolderHistory(path);
   File.WriteAllText(tmp,json.Serialize(stored),utf);
   if(File.Exists(DirectorySettings))File.Replace(tmp,DirectorySettings,null);else File.Move(tmp,DirectorySettings);
  }finally{if(File.Exists(tmp))File.Delete(tmp);}
  destinations.Clear();LoadDestinations();
 }
 IEnumerable<string> ManagedFiles(){
  foreach(string dir in destinations){
   string[] paths;
   try{
    if(!Directory.Exists(dir)||(File.GetAttributes(dir)&FileAttributes.ReparsePoint)!=0)continue;
    paths=ModelFiles(dir,!SamePath.Equals(dir,LegacyRoot)).ToArray();
   }catch(IOException){continue;}catch(UnauthorizedAccessException){continue;}
   foreach(var path in paths)yield return path;
  }
 }
 IEnumerable<string> ModelFiles(string folder,bool custom=false){
  var dir=new DirectoryInfo(folder);
  if(!dir.Exists||(dir.Attributes&FileAttributes.ReparsePoint)!=0)yield break;
  if(!custom||!SamePath.Equals(folder,WindowsDownloads()))foreach(var f in dir.EnumerateFiles()){
   if((f.Attributes&FileAttributes.ReparsePoint)!=0)continue;
   if(f.Name.EndsWith(".gguf",StringComparison.OrdinalIgnoreCase)||temporary.IsMatch(f.Name))yield return f.FullName;
  }
  foreach(var d in dir.EnumerateDirectories()){
   if(custom&&!new[]{"hub","adapters","models","lora"}.Contains(d.Name,SamePath))continue;
   if((d.Attributes&FileAttributes.ReparsePoint)!=0)continue;
   foreach(var path in ModelFiles(d.FullName))yield return path;
  }
 }
 static string GroupPath(string path){
  var match=shard.Match(path);
  return match.Success?path.Substring(0,match.Index)+"-00001-of-"+match.Groups[2].Value+".gguf":path;
 }
 List<LocalEntry> Inventory(){
  var entries=new List<LocalEntry>();
  foreach(var group in ManagedFiles().Distinct(SamePath).GroupBy(GroupPath,SamePath)){
   var files=group.OrderBy(p=>p,SamePath).Select(p=>new FileInfo(p)).ToArray();
   var first=group.Key;
   bool temp=temporary.IsMatch(first);
   bool aux=Auxiliary(first);
   var match=shard.Match(first);
   bool complete=!temp&&files.All(f=>f.Length>0)&&(!match.Success||(files.Length==int.Parse(match.Groups[2].Value)&&
     files.Select((f,i)=>int.Parse(shard.Match(f.Name).Groups[1].Value)==i+1).All(x=>x)));
   string title=temp?temporary.Replace(Path.GetFileName(first),""):Short(first);
   var e=new LocalEntry{Key=first,Title=title,Paths=files.Select(f=>f.FullName).ToArray(),Bytes=files.Sum(f=>f.Length),
    Stamp=String.Join("|",files.Select(f=>f.FullName+"@"+f.Length+"@"+f.LastWriteTimeUtc.Ticks+"@"+f.CreationTimeUtc.Ticks)),
    Ready=complete&&!aux,Unfinished=!complete,
    Kind=temp?"临时文件":aux?(IsLoraFile(first)?"LoRA":"辅助文件"):"主模型",
    Status=temp?(first.Contains(".bad-")?"校验失败":"未完成"):!complete?"不完整":aux?"已下载":"可用"};
   entries.Add(e);
  }
  return entries.OrderByDescending(x=>x.Ready).ThenByDescending(x=>x.Bytes).ToList();
 }
 void ReloadWeights(List<LocalEntry> items){
  var before=weights.SelectedItem as Weight;
  bool prev=loading;loading=true;
  try{
   var paths=new HashSet<string>(items.Where(e=>e.Ready).Select(e=>e.Key),SamePath);
   foreach(var old in weights.Items.Cast<Weight>().ToArray()){
    if(!File.Exists(old.FileName)||(destinations.Any(dir=>old.FileName.StartsWith(dir+"\\",StringComparison.OrdinalIgnoreCase))&&!paths.Contains(old.FileName)))weights.Items.Remove(old);
   }
   foreach(var e in items.Where(e=>e.Ready))Add(e.Key);
   if(before!=null&&weights.Items.Contains(before))weights.SelectedItem=before;
   else if(weights.SelectedItem==null)weights.SelectedIndex=weights.Items.Count==0?-1:0;
   if(saved!=null){SyncEdition();SyncContext();}
  }finally{loading=prev;}
  if(saved!=null)Update();
 }
 List<LocalEntry> WithProtection(){
  var all=Inventory();
  var svc=Existing();
  if(svc!=null){
   var model=Arg(svc.Arguments,"-m");
   if(String.IsNullOrEmpty(model))throw new Exception("无法识别当前模型，暂时禁止删除。");
   var activePath=GroupPath(Absolute(model));
   var extra=Arg(svc.Arguments,"--lora");
   foreach(var e in all){
    if(SamePath.Equals(e.Key,activePath)||(!String.IsNullOrEmpty(extra)&&SamePath.Equals(e.Key,Absolute(extra)))){
     e.Protected=true;e.Status="使用中";
    }
   }
  }
  return all;
 }
 // Open the complete set exclusively and check final paths before marking any file for deletion.
 [DllImport("kernel32.dll",CharSet=CharSet.Unicode,SetLastError=true)]
 static extern SafeFileHandle CreateFile(string path,uint access,uint share,IntPtr security,uint creation,uint flags,IntPtr template);
 [DllImport("kernel32.dll",CharSet=CharSet.Unicode,SetLastError=true)]
 static extern uint GetFinalPathNameByHandle(SafeFileHandle handle,StringBuilder path,uint capacity,uint flags);
 [DllImport("kernel32.dll",SetLastError=true)]
 static extern bool SetFileInformationByHandle(SafeFileHandle handle,int kind,ref int data,uint size);
 void DeleteLocal(LocalEntry requested){
  if(busy||(panel!=null&&panel.Active))throw new Exception("请等待服务切换或下载任务结束。");
  var target=WithProtection().SingleOrDefault(e=>SamePath.Equals(e.Key,requested.Key));
  if(target==null||target.Protected||target.Stamp!=requested.Stamp)throw new Exception("文件已改变或正在使用，已取消删除。");
  var handles=new List<SafeFileHandle>();
  int marked=0;
  try{
   foreach(string file in target.Paths){
    if(!destinations.Any(dir=>Path.GetFullPath(file).StartsWith(dir+"\\",StringComparison.OrdinalIgnoreCase)))throw new Exception("目标不在模型目录中。");
    var handle=CreateFile(file,0x10080,0,IntPtr.Zero,3,0x00200000,IntPtr.Zero);
    handles.Add(handle);
    if(handle.IsInvalid)throw new Exception("文件被占用或不可删除："+Path.GetFileName(file));
    var path=new StringBuilder(32768);
    uint len=GetFinalPathNameByHandle(handle,path,32768,0);
    if(len==0||len>=32768||!SamePath.Equals(path.ToString(),@"\\?\"+file)||(File.GetAttributes(file)&FileAttributes.ReparsePoint)!=0)
     throw new Exception("文件路径校验失败。");
   }
   int yes=1;
   foreach(var handle in handles){
    if(!SetFileInformationByHandle(handle,4,ref yes,4))throw new Exception("Windows 拒绝删除，请检查文件权限。");
    marked++;
   }
  }catch{
   int no=0;
   for(int i=0;i<marked;i++)SetFileInformationByHandle(handles[i],4,ref no,4);
   throw;
  }finally{foreach(var handle in handles)handle.Dispose();}
 }
 class LocalLibrary {
  readonly Picker owner;
  readonly UserControl view;
  readonly DataGrid table;
  List<LocalEntry> all=new List<LocalEntry>();
  LocalEntry pending;
  T Find<T>(string name) where T:FrameworkElement{return (T)view.FindName(name);}
  TextBlock Label(string key){return Find<TextBlock>(key);}
  Button Control(string key){return Find<Button>(key);}
  LocalEntry SelectedRow{get{return table.SelectedItem as LocalEntry;}}
  bool Downloading{get{return owner.panel!=null&&owner.panel.Active;}}
  public LocalLibrary(Picker p){
   owner=p;
   view=owner.ModelView("Library");
   table=Find<DataGrid>("Rows");
   table.SelectionChanged+=(s,e)=>Details();
   table.LoadingRow+=(s,e)=>{var row=e.Row.Item as LocalEntry;if(row!=null)e.Row.ToolTip=String.Join("\n",row.Paths);};
   Find<TextBox>("Query").TextChanged+=(s,e)=>Filter();
   Control("Rescan").Click+=(s,e)=>Scan();
   Control("Locate").Click+=(s,e)=>{
    string path=SelectedRow==null?owner.ModelsRoot:Path.GetDirectoryName(SelectedRow.Paths[0]);
    if(Directory.Exists(path))Process.Start("explorer.exe","\""+path+"\"");
   };
   Control("Choose").Click+=(s,e)=>{
    var row=SelectedRow;
    if(row==null||!row.Ready||!CanSelect(row.Key)){Scan();return;}
    owner.weights.SelectedItem=owner.Add(row.Key);owner.Hint();owner.Navigate("Home");
   };
   Control("Remove").Click+=(s,e)=>{
    var row=SelectedRow;
    if(row==null||row.Protected||Downloading)return;
    var linked=Find<CheckBox>("RemoveCaches");
    linked.IsChecked=false;linked.Visibility=row.Ready||row.Kind=="LoRA"?Visibility.Visible:Visibility.Collapsed;
    pending=row;Label("Summary").Text=row.Title+"   ·   "+row.Count+" 个文件   ·   "+row.Size;
    Find<TextBox>("Paths").Text=String.Join(Environment.NewLine,row.Paths);
    Confirm(true);Control("Cancel").Focus();
   };
   Control("Cancel").Click+=(s,e)=>Confirm(false);
   Control("DeleteNow").Click+=(s,e)=>{
    var row=pending;
    if(row==null)return;
    Confirm(false);
    try{
     var linked=Find<CheckBox>("RemoveCaches").IsChecked==true?
      owner.CacheGroups(true).Where(g=>g.Info!=null&&!g.Active&&(SamePath.Equals(g.Info.Model,row.Key)||SamePath.Equals(g.Info.Adapter,row.Key))).ToList():new List<CacheGroup>();
     owner.DeleteLocal(row);
     string cleaned="";
     if(linked.Count>0)try{cleaned="  另清理缓存 "+Format(owner.CleanCache(linked))+"。";}catch(Exception err){cleaned="  缓存清理失败："+err.Message;}
     if(owner.panel!=null)owner.panel.Invalidate();
     Scan();
     Notice("已删除 "+row.Count+" 个文件，合计 "+row.Size+"。"+cleaned,false);
    }catch(Exception ex){Scan();Notice(ex.Message,true);}
   };
   view.PreviewKeyDown+=(s,e)=>{if(e.Key==System.Windows.Input.Key.Escape){e.Handled=true;if(pending!=null)Confirm(false);else owner.Navigate("Home");}};
  }
  public UserControl Open(){if(pending!=null)Confirm(false);Scan();return view;}
  public void DownloadFinished(){if(pending==null)Scan();}
  void Confirm(bool on){
   foreach(UIElement child in ((Grid)view.Content).Children)child.IsEnabled=!on;
   var cover=Find<Grid>("Confirm");cover.IsEnabled=true;cover.Visibility=on?Visibility.Visible:Visibility.Collapsed;
   if(!on)pending=null;
  }
  void Notice(string text,bool error){
   Label("Notice").Text=text;Label("Notice").Foreground=Ink(error?"#AE3126":"#53697D");
  }
  void Scan(){
   try{
    all=owner.WithProtection();owner.ReloadWeights(all);
    Label("Models").Text=all.Count(x=>x.Ready).ToString();
    Label("Total").Text=Format(all.Sum(x=>x.Bytes));
    long partial=all.Where(x=>x.Unfinished).Sum(x=>x.Bytes);
    Label("Partial").Text=partial==0?"0 B":Format(partial);
    Label("Free").Text=owner.FreeSpace;
    Filter();
   }catch(Exception ex){all.Clear();Filter();Notice(ex.Message,true);}
  }
  void Filter(){
   string key=Find<TextBox>("Query").Text.Trim();
   string prev=SelectedRow==null?null:SelectedRow.Key;
   var shown=all.Where(e=>e.Key.IndexOf(key,StringComparison.OrdinalIgnoreCase)>=0||e.Kind.IndexOf(key,StringComparison.OrdinalIgnoreCase)>=0).ToList();
   table.ItemsSource=shown;
   table.SelectedItem=shown.FirstOrDefault(x=>x.Key==prev)??shown.FirstOrDefault();
   Label("Empty").Text=shown.Count>0?"":all.Count>0?"没有匹配的文件":"模型目录中暂无 GGUF 文件";
   Details();
  }
  void Details(){
   var row=SelectedRow;
   Control("Choose").IsEnabled=row!=null&&row.Ready;
   Control("Remove").IsEnabled=row!=null&&!row.Protected&&!Downloading;
   Label("Details").Text=row==null?owner.ModelsRoot:Path.GetDirectoryName(row.Paths[0])+"   ·   "+row.Bytes.ToString("N0")+" 字节";
   Notice(Downloading?"下载任务运行期间暂不可删除。请在任务结束后刷新。":row!=null&&row.Protected?"正在使用此文件。请先切换模型或停止服务，再删除。":"仅管理已登记下载目录中的文件。分片成组删除，适配器单独管理。",false);
  }
 }
}
