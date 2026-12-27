using System;
using System.IO;
using System.Linq;
using System.Windows.Controls;
using System.Collections.Generic;
using Map=System.Collections.Generic.Dictionary<string,object>;

partial class Picker {
 // Stable identifiers are shared with the Python workers, never arbitrary URLs.
 class SourcePreferences {
  public string model{get;set;}
  public string lora{get;set;}
  public string registry{get;set;}
  public string npm{get;set;}
  public string pypi{get;set;}
  public string github{get;set;}
  public bool direct{get;set;}
  public bool fallback{get;set;}
  public SourcePreferences(){
   model="ms";lora="hf";registry="registry";npm="official";pypi="official";github="release";
   direct=true;fallback=true;
  }
 }
 SourcePreferences sources=new SourcePreferences();
 string SourceFile{get{return SettingFile("download-sources.json");}}
 static readonly Dictionary<string,string[]> SourceIds=new Dictionary<string,string[]>{
  {"model",new[]{"ms","hf"}},{"lora",new[]{"ms","hf"}},{"registry",new[]{"registry","npm","pypi"}},
  {"npm",new[]{"official","npmmirror"}},{"pypi",new[]{"official","ustc","tuna"}},{"github",new[]{"release","api"}}
 };
 void LoadSources(){
  try{
   if(File.Exists(SourceFile))sources=json.Deserialize<SourcePreferences>(File.ReadAllText(SourceFile))??new SourcePreferences();
   else{
    string last=SettingFile("download-selection.json");
    if(File.Exists(last)){
     var old=json.Deserialize<Map>(File.ReadAllText(last));
     if(old.ContainsKey("direct"))sources.direct=Convert.ToBoolean(old["direct"]);
     if(old.ContainsKey("src")){
      if(old.ContainsKey("lora")&&Convert.ToBoolean(old["lora"]))sources.lora=(string)old["src"];
      else sources.model=(string)old["src"];
     }
    }
   }
  }catch(Exception){sources=new SourcePreferences();}
  var defaults=new SourcePreferences();
  foreach(var pair in SourceIds){
   var prop=typeof(SourcePreferences).GetProperty(pair.Key);
   if(!pair.Value.Contains((string)prop.GetValue(sources,null)))prop.SetValue(sources,prop.GetValue(defaults,null),null);
  }
 }
 void ShowSources(UserControl view,SourcePreferences value){
  foreach(var pair in SourceIds){
   var combo=(ComboBox)view.FindName("Source_"+pair.Key);
   combo.SelectedIndex=Array.IndexOf(pair.Value,(string)typeof(SourcePreferences).GetProperty(pair.Key).GetValue(value,null));
  }
  ((CheckBox)view.FindName("DirectMs")).IsChecked=value.direct;
  ((CheckBox)view.FindName("Fallback")).IsChecked=value.fallback;
 }
 void SaveSources(UserControl view){
  var value=new SourcePreferences();
  foreach(var pair in SourceIds){
   var combo=(ComboBox)view.FindName("Source_"+pair.Key);
   typeof(SourcePreferences).GetProperty(pair.Key).SetValue(value,pair.Value[combo.SelectedIndex],null);
  }
  value.direct=((CheckBox)view.FindName("DirectMs")).IsChecked==true;
  value.fallback=((CheckBox)view.FindName("Fallback")).IsChecked==true;
  var tmp=SourceFile+"."+Guid.NewGuid().ToString("N")+".tmp";
  try{
   File.WriteAllText(tmp,json.Serialize(value),utf);
   if(File.Exists(SourceFile))File.Replace(tmp,SourceFile,null);else File.Move(tmp,SourceFile);
  }finally{if(File.Exists(tmp))File.Delete(tmp);}
  sources=value;
 }
}
