using Microsoft.Win32;
using Newtonsoft.Json.Linq;
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;

namespace RBX_Alt_Manager.Classes
{
    public static class ClientSettingsPatcher
    {
        static readonly string Local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        static readonly string[] Bootstrappers = { "Fishstrap", "Bloxstrap", "Voidstrap" }; // these copy their own Modifications\ClientSettings over the version folder at every launch

        /// <summary>Folders holding RobloxPlayerBeta.exe: running clients, the registry, plain Roblox and bootstrapper installs (newest first).</summary>
        static IEnumerable<DirectoryInfo> VersionFolders()
        {
            var found = new List<string>();
            try { foreach (var p in Process.GetProcessesByName("RobloxPlayerBeta")) if (RobloxInstaller.ProcessPath(p) is string f) found.Add(Path.GetDirectoryName(f)); } catch { }
            if (Registry.ClassesRoot.OpenSubKey(@"roblox\DefaultIcon")?.GetValue("") is string icon) try { found.Add(Path.GetDirectoryName(icon.Trim('"').Split(',')[0])); } catch { }
            if (RobloxInstaller.InstalledFolder() is string own) found.Add(own); // Spawnline's own Roblox
            foreach (var root in new[] { "Roblox" }.Concat(Bootstrappers).Select(n => Path.Combine(Local, n, "Versions")).Where(Directory.Exists))
                try { found.AddRange(new DirectoryInfo(root).GetDirectories("version-*").OrderByDescending(d => d.LastWriteTimeUtc).Take(1).Select(d => d.FullName)); } catch { } // one unreadable install must not stop the others
            return found.Where(d => d != null && File.Exists(Path.Combine(d, "RobloxPlayerBeta.exe"))).Distinct(StringComparer.OrdinalIgnoreCase).Select(d => new DirectoryInfo(d));
        }

        internal const string HandlerKey = @"Software\Classes\roblox-player\shell\open\command";
        static readonly System.Text.RegularExpressions.Regex HandlerRx = new System.Text.RegularExpressions.Regex("^\\s*\"?([^\"]+?\\.exe)\"?\\s*(.*)$", System.Text.RegularExpressions.RegexOptions.IgnoreCase);

        internal static string UserHandler() { using var k = Registry.CurrentUser.OpenSubKey(HandlerKey); return k?.GetValue("") as string; }
        internal static bool IsPlayer(string cmd) { var m = HandlerRx.Match(cmd ?? ""); return m.Success && Path.GetFileName(m.Groups[1].Value).StartsWith("RobloxPlayer", StringComparison.OrdinalIgnoreCase); }

        /// <summary>The roblox-player: command of the bootstrapper, also while "Fast browser launch" has pointed the registry at the player.</summary>
        internal static string HandlerCommand()
        {
            string cur = UserHandler() ?? Registry.ClassesRoot.OpenSubKey(@"roblox-player\shell\open\command")?.GetValue("") as string;
            string saved = AccountManager.General.Exists("BrowserHandlerOriginal") ? AccountManager.General.Get<string>("BrowserHandlerOriginal") : "";
            if (RobloxInstaller.IsOurs(cur)) return AccountManager.General.Exists("LauncherPrev_roblox-player") ? AccountManager.General.Get<string>("LauncherPrev_roblox-player") : null; // the launcher before Spawnline's
            return IsPlayer(cur) && !string.IsNullOrEmpty(saved) ? saved : cur;
        }

        /// <summary>Start info that runs the bootstrapper's own command for a launch link, or null when Roblox itself handles links.</summary>
        internal static ProcessStartInfo BootstrapperStart(string uri)
        {
            var m = HandlerRx.Match(HandlerCommand() ?? "");
            if (!m.Success || IsPlayer(m.Value)) return null;
            return new ProcessStartInfo(m.Groups[1].Value, m.Groups[2].Value.Replace("%1", uri)) { UseShellExecute = false };
        }

        /// <summary>RobloxPlayerBeta.exe of the bootstrapper (Fishstrap, Bloxstrap...) that opens roblox-player: links, so "Fast launch" can skip its update check.
        /// Null when Roblox itself opens them (nothing to skip) or no install is found.
        /// Also null when that install is older than Roblox's live version, so the bootstrapper runs and updates it.</summary>
        internal static string BootstrapperPlayer(bool waitForVersion = false)
        {
            var m = HandlerRx.Match(HandlerCommand() ?? "");
            if (!m.Success || IsPlayer(m.Value)) return null;
            string root = Path.Combine(Path.GetDirectoryName(m.Groups[1].Value), "Versions");
            if (!Directory.Exists(root)) return null;
            string exe = new DirectoryInfo(root).GetDirectories("version-*").Select(d => Path.Combine(d.FullName, "RobloxPlayerBeta.exe")).Where(File.Exists).OrderByDescending(File.GetLastWriteTimeUtc).FirstOrDefault();
            string live = LivePlayerVersion(waitForVersion);
            // unknown live version (offline, API down) counts as out of date: the bootstrapper path always works
            return exe != null && live != null && string.Equals(Path.GetFileName(Path.GetDirectoryName(exe)), live, StringComparison.OrdinalIgnoreCase) ? exe : null;
        }

        static string LiveVersion;
        static DateTime LiveChecked;
        static System.Threading.Tasks.Task LiveCheck;
        static readonly System.Net.Http.HttpClient Http = new System.Net.Http.HttpClient { Timeout = TimeSpan.FromSeconds(8) };

        /// <summary>Roblox's current Windows player version ("version-..."), refreshed in the background every 10 minutes; null while unknown.</summary>
        internal static string LivePlayerVersion(bool wait = false)
        {
            if (DateTime.UtcNow - LiveChecked > TimeSpan.FromMinutes(10))
            {
                LiveChecked = DateTime.UtcNow;
                LiveCheck = System.Threading.Tasks.Task.Run(async () =>
                {
                    try { LiveVersion = (string)JObject.Parse(await Http.GetStringAsync("https://clientsettings.roblox.com/v2/client-version/WindowsPlayer"))["clientVersionUpload"] ?? LiveVersion; }
                    catch (Exception x) { Program.Logger.Warn("Roblox version check: " + x.Message); }
                });
            }
            if (wait && LiveVersion == null) try { LiveCheck?.Wait(TimeSpan.FromSeconds(8)); } catch { }
            return LiveVersion;
        }

        /// <summary>"Smoother game" low-detail flags (setting SmoothFlags), only ones on Roblox's allowlist (devforum.roblox.com/t/3966569).</summary>
        static readonly Dictionary<string, string> SmoothFlags = new Dictionary<string, string>
        {
            ["DFFlagTextureQualityOverrideEnabled"] = "True",
            ["DFIntTextureQualityOverride"] = "0",
            ["FIntDebugForceMSAASamples"] = "0",
            ["FIntFRMMinGrassDistance"] = "0",
            ["FIntFRMMaxGrassDistance"] = "0",
            ["DFIntCSGLevelOfDetailSwitchingDistance"] = "0",
            ["DFIntCSGLevelOfDetailSwitchingDistanceL12"] = "0",
            ["DFIntCSGLevelOfDetailSwitchingDistanceL23"] = "0",
            ["DFIntCSGLevelOfDetailSwitchingDistanceL34"] = "0",
        };

        public static void PatchSettings()
        {
            string custom = AccountManager.General.Exists("CustomClientSettings") ? AccountManager.General.Get<string>("CustomClientSettings") : string.Empty;
            bool useCustom = !string.IsNullOrEmpty(custom) && File.Exists(custom);
            bool unlock = AccountManager.General.Get<bool>("UnlockFPS");
            int fps = AccountManager.General.Exists("MaxFPSValue") ? AccountManager.General.Get<int>("MaxFPSValue") : 240;
            // Roblox ignores DFIntTaskSchedulerTargetFps since the Fast Flag allowlist; its own FPS menu setting still works
            if (unlock) try { RobloxTweaks.SetFramerateCap(fps); } catch (Exception x) { Program.Logger.Warn("FPS cap: " + x.Message); }

            bool smooth = AccountManager.General.Exists("SmoothFlags") && AccountManager.General.Get<bool>("SmoothFlags");
            var targets = VersionFolders().Select(d => Path.Combine(d.FullName, "ClientSettings", "ClientAppSettings.json"))
                .Concat(Bootstrappers.Select(n => Path.Combine(Local, n)).Where(Directory.Exists).Select(r => Path.Combine(r, "Modifications", "ClientSettings", "ClientAppSettings.json")))
                .Distinct(StringComparer.OrdinalIgnoreCase).ToList();
            if (targets.Count == 0) { Program.Logger.Error("Can't patch ClientAppSettings: no Roblox install found (RobloxPlayerBeta.exe)"); return; }

            foreach (string file in targets)
            {
                try
                {
                    Directory.CreateDirectory(Path.GetDirectoryName(file));
                    if (useCustom) { File.Copy(custom, file, true); continue; }
                    if (!File.Exists(file) && !smooth) continue;
                    var settings = File.Exists(file) && File.ReadAllText(file).TryParseJson(out JObject s) ? s : new JObject(); // keep the bootstrapper's other flags
                    string before = settings.ToString(Newtonsoft.Json.Formatting.None);
                    settings.Remove("DFIntTaskSchedulerTargetFps"); // not allowlisted, so it does nothing
                    foreach (var f in SmoothFlags) if (smooth) settings[f.Key] = f.Value; else if (settings[f.Key]?.ToString() == f.Value) settings.Remove(f.Key);
                    string after = settings.ToString(Newtonsoft.Json.Formatting.None);
                    if (after != before) File.WriteAllText(file, after);
                }
                catch (Exception x) { Program.Logger.Error($"Can't patch {file}: {x.Message}"); }
            }
        }
    }
}
