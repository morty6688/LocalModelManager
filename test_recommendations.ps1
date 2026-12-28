# Run after build.ps1. Synthetic examples only, no model service or user configuration.
$ErrorActionPreference='Stop'
Add-Type -AssemblyName PresentationFramework
$a=[Reflection.Assembly]::LoadFrom("$PSScriptRoot\bin\Test\LocalModelManager.exe")
$type=$a.GetType('Picker')
$flags=[Reflection.BindingFlags]'Static,NonPublic'
$parse=$type.GetMethod('LegacyScore',$flags)
$rank=$type.GetMethod('RankScores',$flags)
$rows=[Activator]::CreateInstance($rank.GetParameters()[0].ParameterType)
function Add-Sample($ctx,$speed,$delay,$gpu){
 $text="12-28 02:42 · 原版 · q8_0 · GPU 自动 · 8 线程 · 256/128 · FA on"+[char]10+"$ctx · $speed tk/s · 首 token $delay ms · 加载 2.2 s · 显存 $gpu GiB · 内存 2.00 GiB · 64 tokens"
 $item=$parse.Invoke($null,@($text))
 if(!$item.Legacy -or $item.Tune.Threads -ne 8 -or $item.Speed -ne $speed){throw 'legacy parse'}
 if($parse.Invoke($null,@($text.Replace('原版','去锁版'))).Tune){throw 'unknown adapter accepted'}
 $rows.Add($item)
}
Add-Sample 8K 100 500 6
Add-Sample 16K 95 30 3
Add-Sample 128K 75 250 5
Add-Sample 4K 55 120 1
foreach($mode in 0..3){
 $best=$rank.Invoke($null,@($rows,$mode))
 if($best.Context -ne @(8192,16384,131072,4096)[$mode]){throw "wrong winner $mode"}
 "goal=$mode context=$($best.Context)"
}

$level=$type.GetMethod('ResourceLevel',$flags)
foreach($case in @(@(1.0,2.0,0),@(0.9,10.0,1),@(2.0,1.9,1),@(-2.0,1.0,1),@(-2.0,0.9,2))){
 if($level.Invoke($null,@($case[0],$case[1])) -ne $case[2]){throw 'risk level'}
}
$peak=$type.GetMethod('BenchmarkPeak',$flags)
$rows[0].Key='sample'
if($peak.Invoke($null,@($rows,'sample'))){throw 'legacy calibration'}
$rows[0].Legacy=$false
if($peak.Invoke($null,@($rows,'other'))){throw 'wrong key'}
if($peak.Invoke($null,@($rows,'sample')).Gpu -ne 6){throw 'calibration missing'}
