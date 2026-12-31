param([string]$Exe = "$PSScriptRoot\..\build\Release\Spawnline.exe")
$ErrorActionPreference = 'Stop'
Add-Type -Path "$PSScriptRoot\..\packages\Newtonsoft.Json.13.0.3\lib\net45\Newtonsoft.Json.dll"
$asm = [Reflection.Assembly]::LoadFrom((Resolve-Path $Exe))
[Runtime.CompilerServices.RuntimeHelpers]::RunModuleConstructor($asm.ManifestModule.ModuleHandle)
$method = $asm.GetType('RBX_Alt_Manager.AccountManager', $true).GetMethod('ModerationEnd',[Reflection.BindingFlags]'NonPublic,Static')
foreach ($json in 'null','""','"bad date"','{}','[]','123','"0000-00-00T00:00:00Z"') {
    $argsList = New-Object object[] 1
    $argsList[0] = [Newtonsoft.Json.Linq.JToken]::Parse($json)
    if ($null -ne $method.Invoke($null,$argsList)) {throw "Expected no end for $json"}
}
if ($null -ne $method.Invoke($null, (, $null))) { throw "Missing date" }
foreach ($token in ([Newtonsoft.Json.Linq.JToken]::Parse('"2027-01-01T10:00:00Z"')),([Newtonsoft.Json.Linq.JValue]::new('2027-01-01T12:00:00+02:00'))) {
    $result = $method.Invoke($null,(,$token))
    if ($result.ToUniversalTime().ToString('s') -ne '2027-01-01T10:00:00') {throw "Wrong timezone"}
}
'10 moderation date tests passed'
$report = $asm.GetType('RBX_Alt_Manager.AccountManager').GetMethod('BuildProcessReport',[Reflection.BindingFlags]'NonPublic,Static').Invoke($null,$null)
if ($report -notmatch 'Roblox players: [0-9]+' -or $report -notmatch 'Main window') {throw 'Report missing summary'}
$report
