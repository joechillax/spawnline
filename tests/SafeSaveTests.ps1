# Crash-safe saving (Utilities.WriteFileSafe, IniFile.Save). Run with 32-bit PowerShell after a Release build:
# C:\Windows\SysWOW64\WindowsPowerShell\v1.0\powershell.exe -ExecutionPolicy Bypass -File tests\SafeSaveTests.ps1
$ErrorActionPreference = 'Stop'
$asm = [Reflection.Assembly]::LoadFrom((Join-Path (Split-Path $PSScriptRoot) 'build\Release\Spawnline.exe'))
$write = $asm.GetType('Utilities').GetMethod('WriteFileSafe', [type[]]@([string], [string]))
function Save-Text($path, $text) { $write.Invoke($null, @([string]$path, [string]$text)) | Out-Null }
function Assert($ok, $name) { if (-not $ok) { throw "FAILED: $name" }; "ok  $name" }

$dir = Join-Path $env:TEMP ('SpawnlineSafeSave' + [guid]::NewGuid().ToString('N'))
New-Item -ItemType Directory $dir | Out-Null
try {
    $f = "$dir\a.json"
    Save-Text $f 'first'
    Assert ([IO.File]::ReadAllText($f) -eq 'first') 'creates a new file'

    $text = 'caf' + [char]0xE9
    Save-Text $f $text
    $bytes = [IO.File]::ReadAllBytes($f)
    Assert ([Text.Encoding]::UTF8.GetString($bytes) -ceq $text -and $bytes[0] -ne 0xEF) 'replaces it, UTF-8 without BOM'
    Assert (-not (Test-Path "$f.tmp")) 'leaves no temp file'

    $lock = [IO.File]::Open($f, 'Open', 'Read', 'None')
    $failed = $false
    try { Save-Text $f 'third' } catch { $e = $_.Exception; while ($e) { if ($e -is [IO.IOException]) { $failed = $true }; $e = $e.InnerException } }
    $lock.Close()
    Assert $failed 'a locked file gives an IOException'
    Assert ([IO.File]::ReadAllText($f) -ceq $text) 'and the old content stays whole'
    Save-Text $f 'fourth'
    Assert ([IO.File]::ReadAllText($f) -eq 'fourth') 'the next save works again'

    $text = "[General]`r`nKey=a=b`r`nOther=1`r`n`r`n"
    [IO.File]::WriteAllText("$dir\s.ini", $text)
    $ini = [Activator]::CreateInstance($asm.GetType('RBX_Alt_Manager.IniFile'), [object[]]@("$dir\s.ini"))
    $ini.Save("$dir\s2.ini")
    Assert ([IO.File]::ReadAllText("$dir\s2.ini") -ceq $text) 'ini file loads and saves unchanged'
}
finally { Remove-Item $dir -Recurse -Force }
