param([string]$Binary="$PSScriptRoot\bin\Test\LocalModelManager.exe")
$ErrorActionPreference='Stop'
if($PSVersionTable.PSEdition -eq 'Core'){
    powershell.exe -NoProfile -File $PSCommandPath -Binary $Binary
    if($LASTEXITCODE){throw 'Ability tests failed'}
    return
}
Add-Type -AssemblyName PresentationFramework
$assembly=[Reflection.Assembly]::LoadFrom($Binary)
$answerType=$assembly.GetType('Picker+Answer',$true)
$grade=$assembly.GetType('Picker').GetMethod('Grade',[Reflection.BindingFlags]'Static,NonPublic')
function Assert-Grade([int]$index,[string]$text,[double]$expected,[bool]$advanced=$true){
    $answer=[Activator]::CreateInstance($answerType,$true)
    $answer.Text=$text
    $grade.Invoke($null,@($index,$answer,$advanced))
    if($answer.Points -ne $expected){throw "Question $index expected $expected got $($answer.Points) $($answer.Note)"}
}
foreach($n in 1..7){
    $text=Get-Content "$PSScriptRoot\AbilitySuite\key$n.json" -Raw -Encoding utf8
    Assert-Grade ($n-1) $text 10
    $obj=ConvertFrom-Json $text
    $obj.PSObject.Properties.Remove(@($obj.PSObject.Properties.Name)[0])
    Assert-Grade ($n-1) (ConvertTo-Json $obj) 8
    Assert-Grade ($n-1) 'invalid' 0
}
Assert-Grade 3 '[{"id":15,"owner":"小周","hours":0},{"id":2,"owner":null,"hours":0.75},{"id":12,"owner":"小何","hours":1.25}]' 10 $false
$long='{"bin":"B-17","seal":"KZ-7319","qty":184,"price":37,"carrier":"青岚物流","total":6808,"insurance":null,"evidence":[1064,22,936,681,447]}'
Assert-Grade 6 $long 10 $false
Assert-Grade 6 ($long.Replace('KZ-7319','incorrect').Replace(',22,',',23,')) 8.6 $false
"Ability grading passed for $($assembly.Location)"
