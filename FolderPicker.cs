using System;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;

internal static class FolderPicker {
 const uint FOS_PICKFOLDERS=0x20, FOS_FORCEFILESYSTEM=0x40, FOS_PATHMUSTEXIST=0x800, FOS_DONTADDTORECENT=0x02000000;
 const uint SIGDN_FILESYSPATH=0x80058000;
 const int Cancelled=unchecked((int)0x800704C7);

 [ComImport,Guid("DC1C5A9C-E88A-4DDE-A5A1-60F82A20AEF7")]
 class FileOpenDialog {}

 // IFileOpenDialog inherits these slots from IModalWindow and IFileDialog.
 [ComImport,Guid("D57C7288-D4AD-4768-BE02-9D969532D960"),InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
 interface IFileOpenDialog {
  [PreserveSig] int Show(IntPtr owner);
  void SetFileTypes(uint count,IntPtr types);
  void SetFileTypeIndex(uint index);
  void GetFileTypeIndex(out uint index);
  void Advise(IntPtr events,out uint cookie);
  void Unadvise(uint cookie);
  void SetOptions(uint options);
  void GetOptions(out uint options);
  void SetDefaultFolder(IShellItem folder);
  void SetFolder(IShellItem folder);
  void GetFolder(out IShellItem folder);
  void GetCurrentSelection(out IShellItem item);
  void SetFileName([MarshalAs(UnmanagedType.LPWStr)] string name);
  void GetFileName(out IntPtr name);
  void SetTitle([MarshalAs(UnmanagedType.LPWStr)] string title);
  void SetOkButtonLabel([MarshalAs(UnmanagedType.LPWStr)] string text);
  void SetFileNameLabel([MarshalAs(UnmanagedType.LPWStr)] string text);
  void GetResult(out IShellItem item);
 }
 [ComImport,Guid("43826D1E-E718-42EE-BC55-A1E261C37BFE"),InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
 interface IShellItem {
  void BindToHandler(IntPtr context,ref Guid handler,ref Guid iid,out IntPtr result);
  void GetParent(out IShellItem parent);
  void GetDisplayName(uint kind,[MarshalAs(UnmanagedType.LPWStr)] out string name);
 }
 [DllImport("shell32.dll",CharSet=CharSet.Unicode,ExactSpelling=true)]
 static extern int SHCreateItemFromParsingName(string path,IntPtr context,ref Guid iid,out IShellItem item);

 internal static string Choose(Window owner,string initial){
  var dialog=(IFileOpenDialog)new FileOpenDialog();
  IShellItem start=null,result=null;
  try{
   uint flags;
   dialog.GetOptions(out flags);
   dialog.SetOptions(flags|FOS_PICKFOLDERS|FOS_FORCEFILESYSTEM|FOS_PATHMUSTEXIST|FOS_DONTADDTORECENT);
   dialog.SetTitle("选择共享下载目录");
   dialog.SetOkButtonLabel("选择文件夹");
   var iid=typeof(IShellItem).GUID;
   if(Directory.Exists(initial)&&SHCreateItemFromParsingName(initial,IntPtr.Zero,ref iid,out start)==0)
    dialog.SetFolder(start);
   int hr=dialog.Show(new WindowInteropHelper(owner).Handle);
   if(hr==Cancelled)return null;
   Marshal.ThrowExceptionForHR(hr);
   dialog.GetResult(out result);
   string path;
   result.GetDisplayName(SIGDN_FILESYSPATH,out path);
   return path;
  }finally{
   if(result!=null)Marshal.ReleaseComObject(result);
   if(start!=null)Marshal.ReleaseComObject(start);
   Marshal.ReleaseComObject(dialog);
  }
 }
}
