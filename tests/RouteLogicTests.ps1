# Unit tests for the script API's pure logic (ControlServer.LaunchTarget / Names, ClientLogs.Feed), run against the built exe.
# Usage: powershell -NoProfile -ExecutionPolicy Bypass -File src\tests\RouteLogicTests.ps1 [path\to\Spawnline.exe]
param([string]$Exe = "$PSScriptRoot\..\build\Release\Spawnline.exe")
$ErrorActionPreference = 'Stop'
$asm = [Reflection.Assembly]::LoadFrom((Resolve-Path $Exe))
$flags = [Reflection.BindingFlags]'NonPublic,Public,Static'
$cs = $asm.GetType('RBX_Alt_Manager.Classes.ControlServer')
$logs = $asm.GetType('RBX_Alt_Manager.Classes.ClientLogs')
$state = $asm.GetType('RBX_Alt_Manager.Classes.ClientLogs+State')
$fail = 0; $pass = 0
function Check($name, $ok) { if ($ok) { $script:pass++ } else { $script:fail++; Write-Host "FAIL: $name" } }
function Target($place, $job, $link, $saved = $false) {
    try { $r = $cs.GetMethod('LaunchTarget', $flags).Invoke($null, @($place, $job, $link, $saved)); return @{ place = $r.Item1; job = $r.Item2 } }
    catch { return @{ error = $_.Exception.InnerException.Message } }
}

# LaunchTarget
$t = Target '123' '' ''; Check 'place only' ($t.place -eq 123 -and $t.job -eq '')
$t = Target '123' 'abc-job' ''; Check 'place + job' ($t.place -eq 123 -and $t.job -eq 'abc-job')
$link = 'https://www.roblox.com/games/4924922222/Brookhaven?privateServerLinkCode=987654'
$t = Target '' '' $link; Check 'private link gives place' ($t.place -eq 4924922222 -and $t.job -eq $link)
$t = Target '555' '' $link; Check 'explicit place wins over link' ($t.place -eq 555)
$t = Target '' '' 'https://www.roblox.com/share?code=abc123&type=Server'; Check 'share link needs no place' ($t.place -eq 0 -and $t.job -like '*share?code=abc123*')
$t = Target '' '' ''; Check 'nothing given -> error' ($t.error -like 'place missing*')
$t = Target '' '' '' $true; Check 'saved: nothing given is fine' ($t.place -eq 0 -and $t.job -eq '')
$t = Target '77' '' '' $true; Check 'saved: place kept as fallback' ($t.place -eq 77)
$t = Target 'abc' '' '' $true; Check 'saved: bad place still an error' ($t.error -like 'place must be a number*')

# Saved (the saved= flag)
function Saved($v, $p, $j, $l) { try { $cs.GetMethod('Saved', $flags).Invoke($null, @($v, $p, $j, $l)) } catch { 'error: ' + $_.Exception.InnerException.Message } }
Check 'saved left out, nothing given -> true' ((Saved $null '' '' '') -eq $true)
Check 'saved left out, place given -> false' ((Saved $null '5' '' '') -eq $false)
Check 'saved left out, link given -> false' ((Saved '' '' '' 'x') -eq $false)
Check 'saved=true with place -> true' ((Saved 'TRUE' '5' '' '') -eq $true)
Check 'saved=0 -> false' ((Saved '0' '' '' '') -eq $false)
Check 'saved=maybe -> error' ((Saved 'maybe' '' '' '') -like 'error: saved must be*')
$t = Target 'abc' '' ''; Check 'non-number place -> error' ($t.error -like 'place must be a number*')
$t = Target '' '' 'https://www.roblox.com/games/1/x'; Check 'link without code -> error' ($t.error -like 'link must be*')

# Names
$n = $cs.GetMethod('Names', $flags).Invoke($null, @(' a, b ,,c '))
Check 'names split and trim' (($n -join '|') -eq 'a|b|c')
$n = $cs.GetMethod('Names', $flags).Invoke($null, @($null))
Check 'names of null' ($n.Count -eq 0)

# ClientLogs.Feed
$feed = $logs.GetMethod('Feed', $flags)
$s = [Activator]::CreateInstance($state)
$feed.Invoke($null, @($s, "2026-12-18T10:00:00.000Z,1.5,1a2b,6 [FLog::Output] ! Joining game '23d4322f-1f91-4852-abda-63f7ec5df562' place 11872917490 at 10.37.1.13"))
Check 'join sets place' ($s.Place -eq 11872917490)
Check 'join sets job' ($s.Job -eq '23d4322f-1f91-4852-abda-63f7ec5df562')
$feed.Invoke($null, @($s, "2026-12-18T10:05:00.000Z,300.1,1a2b,6 [FLog::Network] Sending disconnect with reason: 277"))
Check 'disconnect kept without time prefix' ($s.LastDisconnect -eq '[FLog::Network] Sending disconnect with reason: 277')
$feed.Invoke($null, @($s, "2026-12-18T10:05:01.000Z,301.1,1a2b,6 [FLog::Network] NetworkClient:Remove"))
Check 'other lines keep the disconnect' ($s.LastDisconnect -ne $null)
$feed.Invoke($null, @($s, "2026-12-18T10:06:00.000Z,360.0,1a2b,6 [FLog::Output] ! Joining game 'fbbb937c-0a07-4b09-997b-b4a2bfada11f' place 14928194914 at 10.194.1.39"))
Check 'new join clears disconnect' ($s.LastDisconnect -eq $null -and $s.Place -eq 14928194914)
$feed.Invoke($null, @($s, "x [FLog::Output] You were kicked from this experience: AFK"))
Check 'kick line counts' ($s.LastDisconnect -like '*kicked from this experience*')
Check 'join sets inGame' ($s.InGame -eq $true)
$feed.Invoke($null, @($s, "2026-12-19T01:40:13.943Z,218.943161,601c,6 [FLog::SingleSurfaceApp] leaveUGCGameInternal"))
Check 'leaving the game counts' ($s.InGame -eq $false -and $s.LastDisconnect -like 'Left the game*')
$feed.Invoke($null, @($s, "2026-12-19T01:40:17.560Z,222.560974,601c,6 [FLog::SingleSurfaceApp] setStage: (stage:Native)"))
Check 'home screen keeps the leave' ($s.LastDisconnect -like 'Left the game*')
$feed.Invoke($null, @($s, "2026-12-19T01:42:42.315Z,86.3,3f7c,6 [FLog::Output] ! Joining game '8686d52f-954b-4bd7-824a-32fa6b47c0d2' place 14928194914 at 10.186.10.135"))
Check 'rejoin clears the leave' ($s.InGame -eq $true -and $s.LastDisconnect -eq $null)
$tp = [Activator]::CreateInstance($state)
$feed.Invoke($null, @($tp, "x [FLog::Output] ! Joining game 'eb1eeb9b-0e4d-48f1-b88b-a203ba54a0e3' place 11872917490 at 10.127.10.209"))
$feed.Invoke($null, @($tp, "2026-12-19T01:42:40.762Z,84.7,686c,6,Info [DFLog::NetworkClient] Client:Disconnect"))
Check 'teleport disconnect is not a leave' ($tp.InGame -eq $true -and $tp.LastDisconnect -eq $null)
$s2 = [Activator]::CreateInstance($state)
$feed.Invoke($null, @($s2, "[DFLog::MegaReplicatorLogDisconnectCleanUpLog] Destroying MegaReplicator."))
Check 'replicator cleanup is not a disconnect' ($s2.LastDisconnect -eq $null)

# RobloxChannel
$rc = $asm.GetType('RBX_Alt_Manager.Classes.RobloxChannel')
$norm = $rc.GetMethod('Normalize', $flags); $valid = $rc.GetMethod('Valid', $flags)
Check 'channel empty -> production' ($norm.Invoke($null, @('')) -eq 'production')
Check 'channel LIVE -> production' ($norm.Invoke($null, @(' LIVE ')) -eq 'production')
Check 'channel lower-cased' ($norm.Invoke($null, @('ZCanary')) -eq 'zcanary')
Check 'channel name valid' ($valid.Invoke($null, @('zintegration_1-a')) -eq $true)
Check 'channel with slash invalid' ($valid.Invoke($null, @('a/b')) -eq $false)
Check 'channel with space invalid' ($valid.Invoke($null, @('a b')) -eq $false)
$info = $rc.GetMethod('InfoAsync', $flags).Invoke($null, @('production')).GetAwaiter().GetResult()
Check 'production info from Roblox' ($info.Item2 -like 'version-*' -and $info.Item1 -match '^\d+\.\d+' -and $info.Item3 -ne $null)
Write-Host "production: $($info.Item1) $($info.Item2) $($info.Item3)"

# RobloxInstaller / PlayerLaunch
$ri = $asm.GetType('RBX_Alt_Manager.Classes.RobloxInstaller')
$pkgs = $ri.GetMethod('ParseManifest', $flags).Invoke($null, @("v0`r`nRobloxApp.zip`r`nABCDEF`r`n100`r`n200`r`nssl.zip`r`n123abc`r`n5`r`n9`r`n"))
Check 'manifest: two packages' ($pkgs.Count -eq 2 -and $pkgs[0].Name -eq 'RobloxApp.zip' -and $pkgs[0].Md5 -eq 'abcdef' -and $pkgs[1].Size -eq 9)
try { $ri.GetMethod('ParseManifest', $flags).Invoke($null, @("v1`nx")) | Out-Null; Check 'manifest: unknown format refused' $false } catch { Check 'manifest: unknown format refused' $true }
$dest = $ri.GetMethod('Destination', $flags)
$none = [string[]]@()
Check 'known package folder' ($dest.Invoke($null, [object[]]@('content-textures3.zip', $none, $none)) -eq 'PlatformContent\pc\textures\')
Check 'app package at the root' ($dest.Invoke($null, [object[]]@('RobloxApp.zip', $none, $none)) -eq '')
$entries = [string[]]@('a\b.png', 'c.json')
$paths = [string[]]@('content\newthing\a\b.png', 'content\newthing\c.json', 'other\c.txt')
Check 'unknown package placed by the file list' ($dest.Invoke($null, [object[]]@('content-newthing.zip', $entries, $paths)) -eq 'content\newthing\')
Check 'installer exe skipped' ($dest.Invoke($null, [object[]]@('RobloxPlayerInstaller.exe', $none, $none)) -eq $null)
$pl = $asm.GetType('RBX_Alt_Manager.Classes.PlayerLaunch'); $cf = $pl.GetMethod('ChannelFor', $flags)
$link = 'roblox-player:1+launchmode:play+gameinfo:x+channel:zbeta+LaunchExp:InApp'
Check 'never change: setting wins' ($cf.Invoke($null, @($link, $true, 'production')) -eq 'production')
Check 'follow link channel' ($cf.Invoke($null, @($link, $false, 'production')) -eq 'zbeta')
Check 'empty link channel is production' ($cf.Invoke($null, @('roblox-player:1+channel:+LaunchExp:InApp', $false, 'zx')) -eq 'production')
Check 'roblox: link without channel' ($cf.Invoke($null, @('roblox://placeId=1', $false, 'zx')) -eq 'production')

# McpClients.Merge
$mc = $asm.GetType('RBX_Alt_Manager.Classes.McpClients'); $merge = $mc.GetMethod('Merge', $flags)
$j = $merge.Invoke($null, [object[]]@('json', '{"mcpServers":{"other":{"command":"x"}},"theme":"dark"}', 'C:\Py\python.exe', 'G:\S\mcp\spawnline_mcp.py')) | ConvertFrom-Json
Check 'mcp json keeps other servers' ($j.mcpServers.other.command -eq 'x' -and $j.theme -eq 'dark')
Check 'mcp json adds spawnline' ($j.mcpServers.spawnline.command -eq 'C:\Py\python.exe' -and $j.mcpServers.spawnline.args[0] -eq 'G:\S\mcp\spawnline_mcp.py')
$v = $merge.Invoke($null, [object[]]@('vscode', '', 'py', 's.py')) | ConvertFrom-Json
Check 'mcp vscode uses servers + stdio' ($v.servers.spawnline.type -eq 'stdio')
$t1 = $merge.Invoke($null, [object[]]@('toml', "model = 'x'`n", 'C:\Py\python.exe', 'G:\S\m.py'))
Check 'mcp toml appended' ($t1 -match "model = 'x'" -and $t1 -match "\[mcp_servers\.spawnline\]" -and $t1 -match "command = 'C:\\Py\\python.exe'")
$t2 = $merge.Invoke($null, [object[]]@('toml', ($t1 + "[other]`na = 1`n"), 'D:\py.exe', 'G:\S\m.py'))
Check 'mcp toml replaced once, other table kept' ((([regex]::Matches($t2, 'mcp_servers\.spawnline')).Count -eq 1) -and $t2 -match 'D:\\py.exe' -and $t2 -match '\[other\]' -and $t2 -notmatch 'C:\\Py')

Write-Host "$pass passed, $fail failed"
exit $fail
