# Spawnline

![Spawnline: run many Roblox accounts at once](docs/preview.png)

Run many Roblox accounts at the same time, from one window.

**[Download Spawnline for Windows](https://github.com/joechillax/spawnline/releases/latest/download/Spawnline-x64.zip)** (64-bit Windows 10 or 11)

## Install

1. Download **Spawnline-x64.zip** with the link above.
2. Right-click the zip, choose **Extract All**, and pick a folder of its own, for example `C:\Spawnline`. Do not run it from inside the zip.
3. Open the folder and double-click **Spawnline.exe**.
4. If Windows shows "Windows protected your PC", click **More info**, then **Run anyway**. This appears because Spawnline is not signed with a paid certificate.

That's it. Spawnline updates itself: when a new version is out, it installs it the next time you open the app.

## First steps

1. Click **Add account** and log in to each Roblox account.
2. Type a game's **Place ID** in the bar at the bottom (or pick one from Recent games).
3. Select the accounts you want, then click **Join**.

To uninstall, close Spawnline and delete its folder. Your accounts are saved in that folder, in `AccountData.json`.

## What it does

- **Multi Roblox, on by default:** open as many Roblox clients as you like.
- **Account cards** that show who is offline, in game, logged out or banned.
- **Join** a game, a server (job ID or private server link) or a random server, and **save** a game per account.
- **Server list** with game search, favorites and player counts.
- **Own Roblox launcher:** Spawnline installs and updates Roblox itself and opens every Roblox link, like a Roblox bootstrapper.
- **Tile Roblox windows** so all clients fit on screen, or turn on **Auto** to re-tile whenever a window opens or closes.
- **Auto rejoin** after a kick, disconnect, crash or leaving a game (off by default), also with your own Python scripts.
- **Random server modes:** any, fewest players or best ping; send several accounts to the same server or spread them out.
- **Alt saver:** clients you are not using run slower, muted and with less memory, so your main one stays smooth.
- **Smoother game** and **low graphics** settings, an **FPS limit**, and a **Roblox cache cleaner**.
- **AI app control (MCP):** let Claude, Cursor, VS Code, Windsurf, Codex, Gemini CLI or LM Studio drive Spawnline (off by default; Settings > Developer > Connect AI apps).
- **Discord alerts** for disconnects and crashes, a **daily scheduled launch**, and **close after N hours**.

Extra features are off until you turn them on in **Settings**.

## Credits and license

Spawnline by **joechillax**, based on [Roblox Account Manager](https://github.com/ic3w0lf22/Roblox-Account-Manager) by ic3w0lf22 and its contributors.

Spawnline is free software under the GPL-3.0 ([LICENSE](LICENSE)), with additional terms in [NOTICE](NOTICE): keep the credits, mark changed versions as changed, and do not use the Spawnline name or logo for them. If you want to build your own account manager, please start from the original Roblox Account Manager.

Not affiliated with Roblox Corporation.

## For developers

Build with Visual Studio 2022 Build Tools:

```powershell
& 'C:\Program Files (x86)\Microsoft Visual Studio\2022\BuildTools\MSBuild\Current\Bin\MSBuild.exe' 'RBX Alt Manager.sln' -p:Configuration=Release '-p:Platform=Any CPU' -m
```

The app is `build\Release\Spawnline.exe`. Publish a release with `.\publish.ps1 1.2.3 "What changed"`.

`RBX Alt Manager/mcp/spawnline_mcp.py` is the MCP server for AI apps (standard-library Python); Spawnline writes it next to the exe and adds it to the apps you pick.
