# Compile the production cleanup logic against disposable local windows only.
$ErrorActionPreference = 'Stop'
$csc = 'C:/Program Files (x86)/Microsoft Visual Studio/2022/BuildTools/MSBuild/Current/Bin/Roslyn/csc.exe'
$name = 'SLTest' + [Guid]::NewGuid().ToString('N').Substring(0,7)
$dir = New-Item -ItemType Directory -Path (Join-Path ([IO.Path]::GetTempPath()) $name)
$source = Get-Content "$PSScriptRoot/../RBX Alt Manager/Classes/ClientReaper.cs" -Raw
$source = $source.Replace('"RobloxPlayerBeta"', '"' + $name + '"').Replace('Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData)', 'AppDomain.CurrentDomain.BaseDirectory')
if ($source.Contains('RobloxPlayerBeta') -or !$source.Contains('GetProcessesByName("' + $name + '")') -or $source.Contains('LocalApplicationData')) { throw 'Test isolation failed' }
$source | Set-Content "$dir/ReaperTest.cs"
& $csc /nologo /define:ISOLATED_REAPER_TEST /out:"$dir/$name.exe" "$dir/ReaperTest.cs" "$PSScriptRoot/ClientReaperTests.cs" "$PSScriptRoot/../RBX Alt Manager/Classes/LaunchWindow.cs"
if ($LASTEXITCODE) { throw 'Build failed' }
& "$dir/$name.exe"
if ($LASTEXITCODE) { throw 'Cleanup tests failed' }
