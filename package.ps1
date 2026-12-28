# Build a clean Windows x64 archive without the local deployment or user settings.
$ErrorActionPreference='Stop'
& "$PSScriptRoot\build.ps1" -Build Release
$stage=Join-Path "$PSScriptRoot\obj" ("package-"+[Guid]::NewGuid())
$deploy=Join-Path $stage 'deployment'
New-Item -ItemType Directory "$deploy\mcp" -Force|Out-Null
foreach($file in 'LocalModelManager.exe','Microsoft.Web.WebView2.Core.dll','Microsoft.Web.WebView2.Wpf.dll','WebView2Loader.dll','download.py','runtime.py','migrate.py','mcp_store.py','updater.py'){
 Copy-Item -LiteralPath "$PSScriptRoot\bin\Release\$file" -Destination $stage
}
'{"mcpServers":{}}'|Set-Content -Encoding ascii -Path "$deploy\mcp.json","$deploy\mcp\available.json"
@('@echo off','exit /b','bin\llama-server.exe --host 127.0.0.1 --port 18080 --metrics -c 4096 -fa on -ctk q8_0 -ctv q8_0 -np 1 -b 256 -ub 128 --fit on --fit-target 2048 --lazy-mode auto --mcp-servers-config mcp.json %EXTRA%')|Set-Content "$deploy\launch.cmd" -Encoding ascii
Copy-Item "$PSScriptRoot\README*.md" -Destination $stage
Compress-Archive -Path "$stage\*" -DestinationPath "$PSScriptRoot\bin\LocalModelManager-win-x64.zip" -Force
