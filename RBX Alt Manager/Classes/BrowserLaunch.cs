using Microsoft.Win32;
using System;
using System.Windows.Forms;

namespace RBX_Alt_Manager.Classes
{
    /// <summary>"Fast browser launch" (setting FastBrowserLaunch): while Spawnline runs, roblox-player: links from the website open the bootstrapper's
    /// RobloxPlayerBeta.exe directly, so the client shows before roblox.com gives up and falls back to Web Play. The bootstrapper's own command is
    /// kept in BrowserHandlerOriginal and put back when Spawnline closes, the setting is turned off, or at the next start after a crash.</summary>
    public static class BrowserLaunch
    {
        const string Saved = "BrowserHandlerOriginal";
        static Timer Tick;

        public static void Start()
        {
            Application.ApplicationExit += (s, e) => Restore();
            Tick = new Timer { Interval = 30000 }; // the bootstrapper re-registers itself when it runs, and its version folder changes on updates
            Tick.Tick += (s, e) => Apply();
            Tick.Start();
            Apply();
        }

        public static void Apply()
        {
            try
            {
                if (RobloxInstaller.Enabled || !AccountManager.General.Get<bool>("FastBrowserLaunch") || !RobloxChannel.IsProduction) { Restore(); return; } // Spawnline's launcher opens links itself // another channel: the launcher must pick the build
                string cur = ClientSettingsPatcher.UserHandler();
                if (string.IsNullOrEmpty(cur)) return; // no per-user handler to swap
                if (!ClientSettingsPatcher.IsPlayer(cur)) Remember(cur); // the bootstrapper's command, newest copy
                string player = ClientSettingsPatcher.BootstrapperPlayer(); // null until Roblox's live version is known and matches
                if (player == null) { Restore(); return; } // Roblox itself opens links, or the install is out of date: let the bootstrapper handle (and update)
                string want = $"\"{player}\" %1";
                if (cur != want) Write(want);
            }
            catch (Exception x) { Program.Logger.Warn("Fast browser launch: " + x.Message); }
        }

        public static void Restore()
        {
            try
            {
                string saved = AccountManager.General.Exists(Saved) ? AccountManager.General.Get<string>(Saved) : "";
                if (string.IsNullOrEmpty(saved)) return;
                if (ClientSettingsPatcher.IsPlayer(ClientSettingsPatcher.UserHandler())) Write(saved);
                Remember("");
            }
            catch (Exception x) { Program.Logger.Warn("Fast browser launch restore: " + x.Message); }
        }

        // saved to disk at once: after a crash the next start must still know what to put back
        static void Remember(string v)
        {
            string old = AccountManager.General.Exists(Saved) ? AccountManager.General.Get<string>(Saved) : "";
            if (old == v) return;
            AccountManager.General.Set(Saved, v);
            AccountManager.IniSettings.Save("SpawnlineSettings.ini");
        }

        static void Write(string v) { using var k = Registry.CurrentUser.CreateSubKey(ClientSettingsPatcher.HandlerKey); k.SetValue("", v); }
    }
}
