# Publish a Spawnline update: bumps the version, builds, tags and uploads Spawnline.exe as a GitHub release.
# Every Spawnline with access to the repo picks it up the next time it starts (Classes/SelfUpdate.cs).
# Usage:  .\publish.ps1 1.1.0 "What changed"
# Assets: Spawnline.exe (what running copies update to) and Spawnline-x64.zip (the README's download link: new installs)
param([Parameter(Mandatory = $true)][string]$Version, [string]$Notes = "")
$ErrorActionPreference = 'Stop'
$root = $PSScriptRoot
$gh = 'C:\Program Files\GitHub CLI\gh.exe'
if ($Version -notmatch '^\d+\.\d+\.\d+$') { throw "Version must look like 1.2.3" }

$info = Join-Path $root 'RBX Alt Manager\Properties\AssemblyInfo.cs'
(Get-Content $info -Raw) -replace 'AssemblyFileVersion\("[\d\.]+"\)', "AssemblyFileVersion(""$Version.0"")" | Set-Content $info -NoNewline -Encoding UTF8

Get-ChildItem (Join-Path $root 'build\Release') -File -ErrorAction SilentlyContinue | Remove-Item -Force  # no DLLs of removed packages in the zip
& 'C:\Program Files (x86)\Microsoft Visual Studio\2022\BuildTools\MSBuild\Current\Bin\MSBuild.exe' (Join-Path $root 'RBX Alt Manager.sln') -p:Configuration=Release '-p:Platform=Any CPU' -m -v:minimal -nologo
if ($LASTEXITCODE -ne 0) { throw "Build failed" }
$exe = Join-Path $root 'build\Release\Spawnline.exe'

git -C $root add -A
git -C $root -c user.name="joechillax" -c user.email="161920481+joechillax@users.noreply.github.com" commit -m "Release v$Version" --allow-empty
git -C $root tag "v$Version"
git -C $root push origin HEAD "v$Version"
$repo = (git -C $root remote get-url origin) -replace '^https://github.com/', '' -replace '\.git$', ''  # never the old upstream remote
$assets = @($exe)
. {  # dot: runs in this scope, so $assets keeps the zip
    # whole app for a fresh install, 64-bit Windows only; no debug files, no old RAM exe
    $stage = Join-Path $env:TEMP "spawnline-zip"; $zip = Join-Path $env:TEMP "Spawnline-x64.zip"
    Remove-Item $stage, $zip -Recurse -Force -ErrorAction SilentlyContinue
    robocopy (Join-Path $root 'build\Release') $stage /E /XD x86 arm64 /XF *.pdb *.xml "RBX Alt Manager.exe" /NFL /NDL /NJH /NJS | Out-Null
    Compress-Archive -Path "$stage\*" -DestinationPath $zip
    $assets += $zip
}
# Bridge release v1.0.27 (old installs from before the 1.0.0 reset update through it): while it exists it stays Latest and gets each new build
$bridge = $false; try { & $gh release view v1.0.27 --repo $repo 2>$null | Out-Null; $bridge = $LASTEXITCODE -eq 0 } catch { }  # "release not found" on stderr throws under Stop
& $gh release create "v$Version" @assets --repo $repo --verify-tag --title "Spawnline $Version" --latest=$(-not $bridge) --notes $(if ($Notes) { $Notes } else { "Spawnline $Version" })
if ($LASTEXITCODE -ne 0) { throw "Release upload failed" }
if ($bridge -and "v$Version" -ne 'v1.0.27') { & $gh release upload v1.0.27 @assets --repo $repo --clobber; if ($LASTEXITCODE -ne 0) { throw "Bridge upload failed" } }
try { Copy-Item $exe 'G:\Spawnline\Spawnline.exe' -Force -ErrorAction Stop } catch { 'Your install updates itself at its next start.' }  # your own install, if Spawnline is closed
"Published v$Version"
