using System;
using System.IO;
using System.Linq;
using System.Xml.Linq;
using System.Xml.XPath;

namespace RBX_Alt_Manager.Classes
{
    // Roblox's own settings file and a cache cleaner.
    internal static class RobloxTweaks
    {
        static string RobloxDir => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Roblox");
        static string SettingsFile => Path.Combine(RobloxDir, "GlobalBasicSettings_13.xml");
        const string Props = "//Item[@class='UserGameSettings']/Properties";

        /// <summary>Lowest graphics for every client on this PC; the file is made read-only so Roblox keeps it.</summary>
        public static void SetLowGraphics(bool on)
        {
            if (!File.Exists(SettingsFile)) throw new FileNotFoundException("Start Roblox once first, so it creates its settings file.", SettingsFile);
            var info = new FileInfo(SettingsFile) { IsReadOnly = false };
            var doc = XDocument.Load(SettingsFile);
            var quality = doc.XPathSelectElement($"{Props}/token[@name='SavedQualityLevel']") ?? throw new InvalidDataException("SavedQualityLevel not found in " + SettingsFile);

            if (on)
            {
                AccountManager.General.Set("SavedQualityBefore", quality.Value);
                quality.Value = "1";
            }
            else quality.Value = AccountManager.General.Exists("SavedQualityBefore") ? AccountManager.General.Get<string>("SavedQualityBefore") : "0"; // 0 = automatic
            doc.Save(SettingsFile);
            info.IsReadOnly = on;
            AccountManager.General.Set("LowGraphics", on ? "true" : "false");
        }

        /// <summary>Roblox's own FPS limit (in-game Maximum frame rate); keeps the file read-only if it already was.</summary>
        public static void SetFramerateCap(int fps)
        {
            if (!File.Exists(SettingsFile)) return;
            var info = new FileInfo(SettingsFile); bool locked = info.IsReadOnly;
            var doc = XDocument.Load(SettingsFile);
            var cap = doc.XPathSelectElement($"{Props}/int[@name='FramerateCap']");
            if (cap == null) { Program.Logger.Warn("FPS limit: Roblox's settings file has no FramerateCap yet. Open Roblox's settings menu once."); return; }
            if (cap.Value == fps.ToString()) return;
            info.IsReadOnly = false;
            try { cap.Value = fps.ToString(); doc.Save(SettingsFile); }
            finally { info.IsReadOnly = locked; }
        }

        /// <summary>Deletes Roblox's download cache and old logs, skipping files in use; returns (files, bytes, cacheSkipped).</summary>
        public static (int Files, long Bytes, bool Partial) CleanCache()
        {
            int files = 0; long bytes = 0;
            var cutoff = DateTime.Now.AddDays(-1);
            // open clients read the asset cache: with any Roblox running, only old logs go
            bool running = System.Diagnostics.Process.GetProcessesByName("RobloxPlayerBeta").Length > 0 || System.Diagnostics.Process.GetProcessesByName("RobloxStudioBeta").Length > 0;
            foreach (var (dir, oldOnly) in new[] { (Path.Combine(RobloxDir, "rbx-storage"), false), (Path.Combine(RobloxDir, "logs"), true), (Path.Combine(Path.GetTempPath(), "Roblox"), false) })
            {
                if (running && !oldOnly) continue;
                if (!Directory.Exists(dir) || dir.IndexOf("Roblox", StringComparison.OrdinalIgnoreCase) < 0) continue; // only Roblox's own folders
                foreach (var f in new DirectoryInfo(dir).EnumerateFiles("*", SearchOption.AllDirectories).ToList())
                {
                    if (oldOnly && f.LastWriteTime > cutoff) continue; // keep today's logs: Spawnline reads them
                    try { long len = f.Length; f.Delete(); files++; bytes += len; } catch { } // in use by a running client
                }
            }
            return (files, bytes, running);
        }
    }
}
