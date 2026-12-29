param([string]$QwenPath,[ValidateSet("Test","Release")][string]$Build="Test")
$ErrorActionPreference="Stop"
$fw="$env:WINDIR\Microsoft.NET\Framework64\v4.0.30319"
$bin="$PSScriptRoot\bin\$Build"
New-Item -ItemType Directory $bin -Force | Out-Null
# Keep the pinned Microsoft WebView2 SDK local to this project.
$version="1.0.2903.40"
$cache="$PSScriptRoot\obj"
$pkg="$cache\WebView2-$version.nupkg"
$hash="EF128016DD1E51C59178C827ED5B8AA3322C57AFA8675D930F8109505542AD74"
New-Item -ItemType Directory $cache -Force|Out-Null
if(!(Test-Path -LiteralPath $pkg)){
 Invoke-WebRequest -UseBasicParsing -Uri "https://api.nuget.org/v3-flatcontainer/microsoft.web.webview2/$version/microsoft.web.webview2.$version.nupkg" -OutFile $pkg
}
if((Get-FileHash -LiteralPath $pkg -Algorithm SHA256).Hash -ne $hash){throw "WebView2 SDK checksum mismatch: $pkg"}
Add-Type -AssemblyName System.IO.Compression.FileSystem
$archive=[IO.Compression.ZipFile]::OpenRead($pkg)
try{
 foreach($part in 'lib/net462/Microsoft.Web.WebView2.Core.dll','lib/net462/Microsoft.Web.WebView2.Wpf.dll','runtimes/win-x64/native/WebView2Loader.dll'){
  [IO.Compression.ZipFileExtensions]::ExtractToFile($archive.GetEntry($part),(Join-Path $bin ([IO.Path]::GetFileName($part))),$true)
 }
}finally{$archive.Dispose()}

$version="0.3.0"
if(Test-Path "$PSScriptRoot\.git"){
 $tag=git -C $PSScriptRoot describe --tags --abbrev=0 --match 'v[0-9]*' 2>$null
 if($tag -match '^v(\d+\.\d+\.\d+)$'){$version=$Matches[1]}
}
('[assembly:System.Reflection.AssemblyVersion("'+$version+'.0")]')|Set-Content "$cache\AppVersion.cs" -Encoding ascii
$abilityResources=Get-ChildItem "$PSScriptRoot\AbilitySuite" -File | Where-Object Extension -in '.txt','.json' | ForEach-Object {"/resource:$($_.FullName),suite.$($_.Name)"}
& "$fw\csc.exe" @abilityResources /nologo "/r:$bin\Microsoft.Web.WebView2.Core.dll" "/r:$bin\Microsoft.Web.WebView2.Wpf.dll" "/resource:$PSScriptRoot\ChatPage.xaml,ChatPage.xaml" /r:System.Windows.Forms.dll /r:System.Drawing.dll /target:winexe /platform:x64 /optimize+ "/out:$bin\LocalModelManager.exe" "/resource:$PSScriptRoot\Main.xaml,Main.xaml" "/resource:$PSScriptRoot\Logs.xaml,Logs.xaml" "/resource:$PSScriptRoot\ToolRouting.js,ToolRouting.js" "$PSScriptRoot\ToolBudget.cs" "$PSScriptRoot\ChatPage.cs" "$PSScriptRoot\LauncherExtras.cs" "$PSScriptRoot\ResourceHistory.cs" "/r:$fw\WPF\PresentationCore.dll" "/r:$fw\WPF\PresentationFramework.dll" "/r:$fw\WPF\WindowsBase.dll" "$PSScriptRoot\FolderPicker.cs" /r:System.Xaml.dll /r:System.Web.Extensions.dll /r:System.Management.dll "$PSScriptRoot\Startup.cs" "$PSScriptRoot\Picker.cs" "$PSScriptRoot\Manager.cs" "$PSScriptRoot\Tune.cs" "$PSScriptRoot\PresetEditor.cs" "$PSScriptRoot\Ability.cs" "$PSScriptRoot\Benchmark.cs" "$PSScriptRoot\Maintenance.cs" "$PSScriptRoot\SteamGames.cs" "$cache\AppVersion.cs" "/resource:$PSScriptRoot\Tune.xaml,Tune.xaml" "/resource:$PSScriptRoot\Benchmark.xaml,Benchmark.xaml" "$PSScriptRoot\DiskCache.cs" "$PSScriptRoot\Operations.cs" "$PSScriptRoot\Context.cs" "$PSScriptRoot\Performance.cs" "/resource:$PSScriptRoot\Performance.xaml,Performance.xaml" "/resource:$PSScriptRoot\Preferences.xaml,Preferences.xaml" "/resource:$PSScriptRoot\Downloads.xaml,Downloads.xaml" "$PSScriptRoot\Downloads.cs" "$PSScriptRoot\Sources.cs" "$PSScriptRoot\McpStore.cs" "/resource:$PSScriptRoot\McpStore.xaml,McpStore.xaml" "/resource:$PSScriptRoot\Library.xaml,Library.xaml" "$PSScriptRoot\Library.cs" "/resource:$PSScriptRoot\Runtime.xaml,Runtime.xaml" "$PSScriptRoot\Runtime.cs"
if($LASTEXITCODE){throw "Compile failed"}
Copy-Item -LiteralPath "$PSScriptRoot\download.py" -Destination $bin -Force
Copy-Item -LiteralPath "$PSScriptRoot\migrate.py" -Destination $bin -Force
Copy-Item -LiteralPath "$PSScriptRoot\runtime.py" -Destination $bin -Force
Copy-Item -LiteralPath "$PSScriptRoot\mcp_store.py" -Destination $bin -Force
Copy-Item -LiteralPath "$PSScriptRoot\updater.py" -Destination $bin -Force
if($QwenPath){[IO.File]::WriteAllText("$bin\Qwen.path",(Resolve-Path $QwenPath).Path)}




