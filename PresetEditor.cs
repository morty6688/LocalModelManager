using System;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Collections.Generic;
using System.Windows.Threading;

partial class Picker {
 readonly Profile launcherEntry=new Profile{Name="启动台当前配置"};
 readonly Profile freshEntry=new Profile{Name="新预设草稿"};
 readonly DispatcherTimer adviceDelay=new DispatcherTimer{Interval=TimeSpan.FromMilliseconds(320)};
 bool editingFields,dirty,confirmRemoval;
 int editorLimit;
 Profile editing;
 Tuning draftTune;
 ComboBox EditorModel{get{return TuneUI<ComboBox>("SceneModel");}}
 ComboBox EditorAdapter{get{return TuneUI<ComboBox>("SceneAdapter");}}
 ComboBox EditorContext{get{return TuneUI<ComboBox>("SceneContext");}}
 TextBox EditorName{get{return TuneUI<TextBox>("SceneName");}}
 Panel EditorTools{get{return TuneUI<Panel>("SceneTools");}}
 void SceneStatus(string msg,bool bad=false){
  if(tuning==null)return;
  var t=TuneUI<TextBlock>("SceneStatus");t.Text=msg;t.Foreground=Ink(bad?"#B42318":"#087765");
 }
 Action pendingSwitch;
 void RequestSwitch(Action next){
  if(!dirty){next();return;}
  pendingSwitch=next;
  SwitchActions(true);
  SceneStatus("当前修改尚未保存，是否放弃？",true);
 }
 void SwitchActions(bool ask){
  foreach(string k in new[]{"DiscardChange","KeepEditing"})TuneUI<Button>(k).Visibility=ask?Visibility.Visible:Visibility.Collapsed;
  foreach(string k in new[]{"ConfirmScene","ApplyScene","UndoScene"})TuneUI<Button>(k).Visibility=ask?Visibility.Collapsed:Visibility.Visible;
  if(!ask)pendingSwitch=null;
 }
 void EndEdit(){
  if(tuning==null)return;
  SwitchActions(false);confirmRemoval=false;
  TuneUI<Button>("DeleteScene").Content="删除";
 }
 bool NameExists(string name,Profile except=null){
  return custom.Concat(builtins).Concat(new[]{launcherEntry,freshEntry}).Any(p=>p!=except&&String.Equals(name,p.Name,StringComparison.OrdinalIgnoreCase));
 }
 string FreeName(string basis){
  basis=basis.Trim();if(basis.Length>27)basis=basis.Substring(0,27);
  string name=basis;
  for(int n=2;NameExists(name);n++)name=basis+" "+n;
  return name;
 }
 Options EditorOptions(){
  var m=EditorModel.SelectedItem as Weight;
  var item=EditorAdapter.SelectedItem as ComboBoxItem;
  return new Options{FileName=m==null?null:m.FileName,Context=Tokens(EditorContext.Text),Tune=draftTune,
   Heretic=EditorAdapter.SelectedIndex==1,AdapterPath=item==null?null:item.Tag as string};
 }
 string[] DraftTools(){return EditorTools.Children.OfType<CheckBox>().Where(x=>x.IsChecked==true).Select(x=>(string)x.Tag).ToArray();}
 void ToolHeader(){
  var tools=EditorTools.Children.OfType<CheckBox>().Where(x=>x.IsChecked==true).ToArray();
  TuneUI<Expander>("ToolOptions").Header="MCP 工具   ·   "+tools.Length+" 项    "+String.Join("、",tools.Take(3).Select(x=>x.Content.ToString()))+(tools.Length>3?" 等":"");
 }
 void DraftChanged(bool evaluate=true){
  if(editingFields)return;
  dirty=true;EndEdit();
  SceneStatus("有未保存的修改。保存预设不会改变启动台。");
  if(!evaluate)return;
  ++suggestSeq;suggestion=null;
  TuneUI<Button>("SaveAdvice").IsEnabled=TuneUI<Button>("UseAdvice").IsEnabled=false;
  adviceDelay.Stop();adviceDelay.Start();
 }
 void LoadModelFields(Options o,bool changed){
  bool valid=CanSelect(o.FileName);
  editorLimit=valid?GgufContext.Read(o.FileName):0;
  EditorAdapter.Items.Clear();
  EditorAdapter.Items.Add(new ComboBoxItem{Content="原版"});
  EditorAdapter.Items.Add(new ComboBoxItem{Content="去锁版",IsEnabled=Compatible(o.FileName)});
  int index=o.Heretic&&!changed?1:0;
  foreach(var old in edition.Items.Cast<ComboBoxItem>().Skip(2)){
   var item=new ComboBoxItem{Content=old.Content.ToString(),Tag=old.Tag,ToolTip=old.Tag};
   if(!changed&&o.AdapterPath!=null&&SamePath.Equals(o.AdapterPath,item.Tag as string))index=EditorAdapter.Items.Count;
   EditorAdapter.Items.Add(item);
  }
  if(!changed&&o.AdapterPath!=null&&index==0)index=EditorAdapter.Items.Add(new ComboBoxItem{Content="缺失的 LoRA",Tag=o.AdapterPath});
  EditorAdapter.SelectedIndex=index;
  int max=editorLimit>0?editorLimit:32768;
  EditorContext.Items.Clear();
  int current=changed?Math.Min(max,o.Context):o.Context;
  foreach(int n in CommonContexts(editorLimit,current))EditorContext.Items.Add(Length(n));
  EditorContext.Text=Length(current);
  EditorContext.ToolTip=editorLimit>0?"模型上限 "+Length(editorLimit):"可输入 4096 或 4K";
 }
 void Populate(Profile entry,Options o,string[] tools,string name){
  editingFields=true;adviceDelay.Stop();EndEdit();
  try{
   editing=entry;
   var rows=new List<Profile>{launcherEntry};
   if(entry==freshEntry)rows.Add(freshEntry);
   rows.AddRange(custom);rows.AddRange(builtins);
   SceneList.ItemsSource=rows;SceneList.SelectedItem=entry;
   EditorName.Text=name;
   var models=weights.Items.Cast<Weight>().ToList();
   if(o.FileName!=null&&!models.Any(x=>SamePath.Equals(x.FileName,o.FileName)))models.Add(new Weight{FileName=o.FileName,Label=Short(o.FileName)+"（未找到）"});
   EditorModel.ItemsSource=models;
   EditorModel.SelectedItem=models.FirstOrDefault(x=>SamePath.Equals(x.FileName,o.FileName));
   LoadModelFields(o,false);
   EditorTools.Children.Clear();
   foreach(string key in checks.Keys.Concat(tools).Distinct()){
    bool has=checks.ContainsKey(key);
    var box=new CheckBox{Tag=key,Content=has?System.Windows.Automation.AutomationProperties.GetName(checks[key]):key+"（未安装）",IsChecked=tools.Contains(key),Margin=new Thickness(0,5,6,5),ToolTip=key};
    box.Checked+=ToolEdited;box.Unchecked+=ToolEdited;
    EditorTools.Children.Add(box);
   }
   ToolHeader();draftTune=o.Tune;FillTune(draftTune);
   TuneUI<Button>("DeleteScene").IsEnabled=custom.Contains(entry)&&!profileError;
   TuneUI<Button>("ConfirmScene").Content=custom.Contains(entry)?"保存修改":"保存预设";
   TuneUI<Button>("ConfirmScene").IsEnabled=!profileError;
   dirty=false;
   SceneStatus(profileError?"预设文件读取失败，禁止覆盖。":entry==freshEntry?"请填写名称，编辑完成后点「保存预设」。":custom.Contains(entry)?"直接修改名称即可重命名。保存后可单独应用。":"保存将创建自定义预设，启动台配置保持不变。",profileError);
  }finally{editingFields=false;}
  Suggest();
 }
 void ToolEdited(object sender,RoutedEventArgs e){ToolHeader();DraftChanged(false);}
 void LoadEntry(Profile entry){
  var o=Current();string[] tools=Selected();string name=FreeName("我的预设");
  if(entry!=launcherEntry&&entry!=freshEntry){
   var p=entry;
   if(custom.Contains(p)){
    o.FileName=p.FileName;o.Heretic=p.Heretic;o.AdapterPath=p.AdapterPath;
    o.Context=p.Context;tools=p.Tools;name=p.Name;
   }else{
    tools=p.Tools.Where(checks.ContainsKey).ToArray();
    o.Context=Math.Min(p.Context,contextLimit>0?contextLimit:32768);
    name=FreeName(p.Name+" 副本");
   }
   o.Tune=p.Parameters;
  }
  Populate(entry,o,tools,name);
  if(builtins.Contains(entry)&&entry.Tools.Any(k=>!checks.ContainsKey(k)))SceneStatus("已跳过未安装的 MCP："+String.Join("、",entry.Tools.Where(k=>!checks.ContainsKey(k))));
 }
 void NewEntry(bool copy){
  if(copy){Populate(freshEntry,EditorOptions(),DraftTools(),FreeName(EditorName.Text.Trim()+" 副本"));dirty=true;}
  else LoadEntry(freshEntry);
  TuneUI<ScrollViewer>("EditorScroll").ScrollToTop();EditorName.Focus();EditorName.SelectAll();
 }
 Profile Capture(bool recommended=false){
  var o=EditorOptions();
  if(recommended){
   if(suggestion==null||!SameOptions(o,suggestedFor))throw new IOException("请先重新评估。");
   o.Context=suggestedSize;o.Tune=suggestion;
  }
  if(!CanSelect(o.FileName))throw new IOException("请选择本地模型。");
  ValidateFile(o.FileName);
  string error=ContextError(o.Context,editorLimit);if(error!=null)throw new IOException(error);
  if(o.Heretic&&!Compatible(o.FileName)||o.AdapterPath!=null&&!File.Exists(o.AdapterPath))throw new IOException("请检查所选 LoRA。");
  var tools=DraftTools();
  if(tools.Any(k=>!checks.ContainsKey(k)))throw new IOException("请取消缺失的 MCP，或先安装。");
  o.Tune.Apply(LaunchTemplate());
  string name=EditorName.Text.Trim();
  if(recommended)name=FreeName((name.Length==0?"智能":name.Substring(0,Math.Min(name.Length,22)))+" · "+goals[Goal]);
  return new Profile{Name=name,FileName=o.FileName,Context=o.Context,Parameters=o.Tune,Tools=tools,Heretic=o.Heretic,AdapterPath=o.AdapterPath};
 }
 void CommitEntry(bool recommended=false,bool remove=false){
  if(busy||profileError)return;
  try{
   var old=!recommended&&custom.Contains(editing)?editing:null;
   if(remove&&old==null)return;
   var next=remove?null:Capture(recommended);
   if(next!=null&&(next.Name.Length==0||NameExists(next.Name,old)))throw new IOException("请输入未被占用的预设名称。");
   if((File.Exists(ProfilePath)?File.ReadAllText(ProfilePath):null)!=profileRevision)throw new IOException("预设文件已变更，请重新打开管理器。");
   var list=custom.ToList();
   if(remove)list.Remove(old);else if(old==null)list.Add(next);else list[list.IndexOf(old)]=next;
   SaveResourceFile(ProfilePath,list);LoadProfiles();SyncScenes();
   LoadEntry(remove?launcherEntry:custom.First(p=>p.Name==next.Name));
   SceneStatus(remove?"已删除「"+old.Name+"」，保留启动台配置。":"已保存「"+next.Name+"」，未更改启动台。");
  }catch(Exception ex){SceneStatus(ex.Message,true);}
 }
 void SetupScenes(){
  adviceDelay.Tick+=(s,e)=>{adviceDelay.Stop();Suggest();};
  SceneList.SelectionChanged+=(s,e)=>{
   if(editingFields||Preview==null)return;
   var next=Preview;
   if(dirty){editingFields=true;SceneList.SelectedItem=editing;editingFields=false;}
   RequestSwitch(()=>LoadEntry(next));
  };
  TuneUI<Button>("DiscardChange").Click+=(s,e)=>{var next=pendingSwitch;EndEdit();if(next!=null)next();};
  TuneUI<Button>("KeepEditing").Click+=(s,e)=>{EndEdit();SceneStatus("已保留当前修改。");};
  EditorName.TextChanged+=(s,e)=>DraftChanged(false);
  EditorModel.SelectionChanged+=(s,e)=>{
   if(editingFields)return;
   editingFields=true;
   try{LoadModelFields(EditorOptions(),true);}finally{editingFields=false;}
   DraftChanged();
  };
  EditorAdapter.SelectionChanged+=(s,e)=>DraftChanged();
  System.ComponentModel.DependencyPropertyDescriptor.FromProperty(ComboBox.TextProperty,typeof(ComboBox)).AddValueChanged(EditorContext,(s,e)=>DraftChanged());
  foreach(string id in new[]{"SelectAllTools","NoTools"})TuneUI<Button>(id).Click+=(s,e)=>{
   editingFields=true;foreach(CheckBox box in EditorTools.Children)box.IsChecked=((Button)s).Name=="SelectAllTools"&&checks.ContainsKey((string)box.Tag);
   editingFields=false;DraftChanged(false);
  };
  TuneUI<Button>("SaveScene").Click+=(s,e)=>RequestSwitch(()=>NewEntry(false));
  TuneUI<Button>("CopyScene").Click+=(s,e)=>NewEntry(true);
  TuneUI<Button>("ConfirmScene").Click+=(s,e)=>CommitEntry();
  TuneUI<Button>("SaveAdvice").Click+=(s,e)=>CommitEntry(true);
  TuneUI<Button>("ApplyScene").Click+=(s,e)=>{
   try{var p=Capture();p.Name="编辑器配置";if(ApplyProfile(p))Navigate("Home");}
   catch(Exception ex){SceneStatus(ex.Message,true);}
  };
  TuneUI<Button>("UndoScene").Click+=(s,e)=>LoadEntry(editing==freshEntry?launcherEntry:editing);
  TuneUI<Button>("DeleteScene").Click+=(s,e)=>{
   if(confirmRemoval){CommitEntry(false,true);return;}
   confirmRemoval=true;((Button)s).Content="确认删除";SceneStatus("再次点击以删除「"+editing.Name+"」，不影响启动台。",true);
  };
 }
}
