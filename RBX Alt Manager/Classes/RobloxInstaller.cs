using Microsoft.Win32;
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;

namespace RBX_Alt_Manager.Classes
{
    /// <summary>Spawnline's own Roblox launcher: downloads and updates the Windows player from Roblox's servers into
    /// &lt;Spawnline&gt;\Roblox\Versions\&lt;version-guid&gt;, and opens every roblox-player: / roblox: link (Spawnline.exe --player "%1").
    /// On for everyone (owner 2026-12-18). ini SpawnlineLauncher=false gives the links back to the previous launcher.</summary>
    internal static class RobloxInstaller
    {
        public static string Root => Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "Roblox");
        public static string VersionsDir => Path.Combine(Root, "Versions");
        public static bool Enabled => !AccountManager.General.Exists("SpawnlineLauncher") || AccountManager.General.Get<bool>("SpawnlineLauncher");

        const string Setup = "https://setup.rbxcdn.com/";
        const string Done = ".spawnline-complete"; // written last: a folder without it is a broken download
        static readonly HttpClient Http = new HttpClient { Timeout = Timeout.InfiniteTimeSpan };
        static readonly HttpClient Quick = new HttpClient { Timeout = TimeSpan.FromSeconds(6) };

        // where each package of the Windows player unpacks (inside the version folder)
        static readonly Dictionary<string, string> Map = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            ["RobloxApp.zip"] = "", ["redist.zip"] = "", ["WebView2.zip"] = "",
            ["shaders.zip"] = @"shaders\", ["ssl.zip"] = @"ssl\", ["WebView2RuntimeInstaller.zip"] = @"WebView2RuntimeInstaller\",
            ["content-avatar.zip"] = @"content\avatar\", ["content-configs.zip"] = @"content\configs\", ["content-fonts.zip"] = @"content\fonts\",
            ["content-sky.zip"] = @"content\sky\", ["content-sounds.zip"] = @"content\sounds\", ["content-textures2.zip"] = @"content\textures\",
            ["content-models.zip"] = @"content\models\", ["content-textures3.zip"] = @"PlatformContent\pc\textures\",
            ["content-terrain.zip"] = @"PlatformContent\pc\terrain\", ["content-platform-fonts.zip"] = @"PlatformContent\pc\fonts\",
            ["content-platform-dictionaries.zip"] = @"PlatformContent\pc\shared_compression_dictionaries\",
            ["extracontent-luapackages.zip"] = @"ExtraContent\LuaPackages\", ["extracontent-translations.zip"] = @"ExtraContent\translations\",
            ["extracontent-models.zip"] = @"ExtraContent\models\", ["extracontent-textures.zip"] = @"ExtraContent\textures\",
            ["extracontent-places.zip"] = @"ExtraContent\places\",
        };

        [System.Runtime.InteropServices.DllImport("kernel32.dll", CharSet = System.Runtime.InteropServices.CharSet.Unicode)]
        static extern bool QueryFullProcessImageName(Microsoft.Win32.SafeHandles.SafeProcessHandle process, int flags, System.Text.StringBuilder name, ref int size);

        /// <summary>Exe path of a process; works on 64-bit Roblox from 32-bit Spawnline (Process.MainModule throws there). Null when unknown.</summary>
        internal static string ProcessPath(Process p)
        {
            try { using (var h = LimitedHandle.Open(p.Id, LimitedHandle.QueryLimited)) { if (h == null) return null; var sb = new System.Text.StringBuilder(1024); int n = sb.Capacity; return QueryFullProcessImageName(h, 0, sb, ref n) ? sb.ToString(0, n) : null; } }
            catch { return null; }
        }

        internal class Package { public string Name, Md5; public long Packed, Size; }

        /// <summary>rbxPkgManifest.txt: "v0", then name / md5 / packed size / size for each package.</summary>
        internal static List<Package> ParseManifest(string text)
        {
            var lines = text.Replace("\r", "").Split('\n').Select(l => l.Trim()).ToList();
            if (lines.Count == 0 || lines[0] != "v0") throw new Exception("unknown package list format: " + (lines.FirstOrDefault() ?? ""));
            var list = new List<Package>();
            for (int i = 1; i + 3 < lines.Count; i += 4)
            {
                if (lines[i].Length == 0) break;
                list.Add(new Package { Name = lines[i], Md5 = lines[i + 1].ToLowerInvariant(), Packed = long.Parse(lines[i + 2]), Size = long.Parse(lines[i + 3]) });
            }
            return list;
        }

        /// <summary>Folder for a package: the known map, else worked out from rbxManifest.txt (every file path of the version). Null: skip it.</summary>
        internal static string Destination(string package, ICollection<string> zipEntries, ICollection<string> manifestPaths)
        {
            if (Map.TryGetValue(package, out var known)) return known;
            if (!package.EndsWith(".zip", StringComparison.OrdinalIgnoreCase)) return null; // installers and the like
            var votes = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
            foreach (var e in zipEntries.Where(e => !e.EndsWith("\\")).Take(50))
                foreach (var m in manifestPaths.Where(p => p.EndsWith("\\" + e, StringComparison.OrdinalIgnoreCase) || string.Equals(p, e, StringComparison.OrdinalIgnoreCase)))
                {
                    string prefix = m.Substring(0, m.Length - e.Length);
                    votes[prefix] = votes.TryGetValue(prefix, out int n) ? n + 1 : 1;
                }
            return votes.Count == 0 ? null : votes.OrderByDescending(v => v.Value).First().Key;
        }

        /// <summary>Newest complete install, or null.</summary>
        public static string InstalledFolder()
        {
            try
            {
                return new DirectoryInfo(VersionsDir).GetDirectories("version-*")
                    .Where(d => File.Exists(Path.Combine(d.FullName, Done)) && File.Exists(Path.Combine(d.FullName, "RobloxPlayerBeta.exe")))
                    .OrderByDescending(d => File.GetLastWriteTimeUtc(Path.Combine(d.FullName, Done))).Select(d => d.FullName).FirstOrDefault();
            }
            catch { return null; }
        }

        public static string InstalledVersion => Path.GetFileName(InstalledFolder() ?? "");

        /// <summary>The live version guid of a channel (short timeout), or null when Roblox can't be reached.</summary>
        static async Task<string> LiveGuid(string channel)
        {
            try
            {
                if (RobloxChannel.Normalize(channel) == "production")
                {
                    string body = await Quick.GetStringAsync("https://clientsettingscdn.roblox.com/v2/client-version/WindowsPlayer/channel/LIVE");
                    return Regex.Match(body, "\"clientVersionUpload\"\\s*:\\s*\"([^\"]*)\"").Groups[1].Value is string g && g.StartsWith("version-") ? g : null;
                }
                return (await RobloxChannel.InfoAsync(channel)).Guid;
            }
            catch (Exception x) { Program.Logger.Warn("Roblox version check: " + x.Message); return null; }
        }

        /// <summary>RobloxPlayerBeta.exe of the newest Roblox for this channel; downloads it first when needed.
        /// Roblox unreachable: the installed one. progress: text and percent (-1 = no percent).</summary>
        public static async Task<string> EnsureAsync(string channel = "production", Action<string, int> progress = null)
        {
            channel = RobloxChannel.Normalize(channel);
            string guid = await LiveGuid(channel);
            string have = InstalledFolder();
            if (guid == null)
            {
                if (have != null) return Path.Combine(have, "RobloxPlayerBeta.exe");
                throw new Exception("Roblox's servers can't be reached and Roblox is not installed yet");
            }
            string dir = Path.Combine(VersionsDir, guid);
            if (File.Exists(Path.Combine(dir, Done))) return Path.Combine(dir, "RobloxPlayerBeta.exe");

            // Spawnline and a --player launch may both want to update: a lock file (a Mutex must be released on the thread that took it, and await changes threads)
            Directory.CreateDirectory(Root);
            FileStream gate = null;
            for (var wait = Stopwatch.StartNew(); gate == null; )
                try { gate = new FileStream(Path.Combine(Root, "install.lock"), FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None); }
                catch (IOException) when (wait.Elapsed < TimeSpan.FromMinutes(15)) { progress?.Invoke("Waiting for another Roblox update", -1); await Task.Delay(1000); }
            using (gate)
            {
                if (File.Exists(Path.Combine(dir, Done))) return Path.Combine(dir, "RobloxPlayerBeta.exe"); // the other one finished it
                await Install(guid, channel, dir, progress);
            }
            Cleanup(dir);
            return Path.Combine(dir, "RobloxPlayerBeta.exe");
        }

        static async Task Install(string guid, string channel, string dir, Action<string, int> progress)
        {
            string base_ = Setup + (channel == "production" ? "" : "channel/" + channel + "/") + guid + "-";
            Program.Logger.Info($"Installing Roblox {guid} ({channel})");
            progress?.Invoke("Getting Roblox's file list", -1);
            var packages = ParseManifest(await Http.GetStringAsync(base_ + "rbxPkgManifest.txt"));
            List<string> paths = null; // rbxManifest.txt, only needed for a package Spawnline does not know yet

            string temp = Path.Combine(Root, "Downloads");
            Directory.CreateDirectory(temp);
            if (Directory.Exists(dir)) Directory.Delete(dir, true); // a broken earlier try
            Directory.CreateDirectory(dir);

            long total = packages.Where(p => p.Name.EndsWith(".zip", StringComparison.OrdinalIgnoreCase)).Sum(p => p.Packed), done = 0;
            foreach (var p in packages)
            {
                if (!p.Name.EndsWith(".zip", StringComparison.OrdinalIgnoreCase)) continue; // RobloxPlayerInstaller.exe and the like
                string file = Path.Combine(temp, guid + "-" + p.Name);
                for (int attempt = 1; ; attempt++)
                {
                    try
                    {
                        if (!(File.Exists(file) && Md5(file) == p.Md5)) await Download(base_ + p.Name, file, n => progress?.Invoke("Downloading Roblox", total > 0 ? (int)((done + n) * 100 / total) : -1));
                        if (Md5(file) != p.Md5) throw new Exception($"{p.Name} is damaged (checksum)");
                        break;
                    }
                    catch when (attempt < 3) { try { File.Delete(file); } catch { } await Task.Delay(1500 * attempt); }
                }
                done += p.Packed;

                using (var zip = ZipFile.OpenRead(file))
                {
                    var entries = zip.Entries.Select(e => e.FullName.Replace('/', '\\')).ToList();
                    if (!Map.ContainsKey(p.Name) && paths == null)
                        paths = (await Http.GetStringAsync(base_ + "rbxManifest.txt")).Replace("\r", "").Split('\n').Where((l, i) => i % 2 == 0 && l.Length > 0).ToList();
                    string sub = Destination(p.Name, entries, paths ?? new List<string>());
                    if (sub == null) { Program.Logger.Warn($"Roblox package {p.Name}: unknown folder, skipped"); continue; }
                    string target = Path.GetFullPath(Path.Combine(dir, sub));
                    foreach (var e in zip.Entries)
                    {
                        string to = Path.GetFullPath(Path.Combine(target, e.FullName.Replace('/', '\\')));
                        if (!to.StartsWith(Path.GetFullPath(dir) + "\\", StringComparison.OrdinalIgnoreCase)) continue; // no paths outside the version folder
                        if (e.FullName.EndsWith("/") || e.FullName.EndsWith("\\")) { Directory.CreateDirectory(to); continue; }
                        Directory.CreateDirectory(Path.GetDirectoryName(to));
                        e.ExtractToFile(to, true);
                    }
                }
                try { File.Delete(file); } catch { }
            }

            File.WriteAllText(Path.Combine(dir, "AppSettings.xml"), "<?xml version=\"1.0\" encoding=\"UTF-8\"?>\r\n<Settings>\r\n\t<ContentFolder>content</ContentFolder>\r\n\t<BaseUrl>http://www.roblox.com</BaseUrl>\r\n</Settings>\r\n");
            if (!File.Exists(Path.Combine(dir, "RobloxPlayerBeta.exe"))) throw new Exception("RobloxPlayerBeta.exe missing after install");
            File.WriteAllText(Path.Combine(dir, Done), DateTime.UtcNow.ToString("o"));
            Program.Logger.Info($"Installed Roblox {guid}");
            progress?.Invoke("Roblox is up to date", 100);
        }

        static async Task Download(string url, string file, Action<long> read)
        {
            using (var r = await Http.GetAsync(url, HttpCompletionOption.ResponseHeadersRead))
            {
                r.EnsureSuccessStatusCode();
                using (var src = await r.Content.ReadAsStreamAsync())
                using (var dst = new FileStream(file, FileMode.Create, FileAccess.Write, FileShare.None, 81920, true))
                {
                    var buf = new byte[81920]; long n = 0; int k; var tick = Stopwatch.StartNew();
                    while ((k = await src.ReadAsync(buf, 0, buf.Length)) > 0)
                    {
                        await dst.WriteAsync(buf, 0, k); n += k;
                        if (tick.ElapsedMilliseconds > 200) { read(n); tick.Restart(); }
                    }
                    read(n);
                }
            }
        }

        internal static string Md5(string file)
        {
            using (var md5 = MD5.Create()) using (var s = File.OpenRead(file))
                return BitConverter.ToString(md5.ComputeHash(s)).Replace("-", "").ToLowerInvariant();
        }

        /// <summary>Deletes older versions that no running client uses, and leftover downloads.</summary>
        static void Cleanup(string keep)
        {
            var used = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var p in Process.GetProcessesByName("RobloxPlayerBeta")) using (p) if (ProcessPath(p) is string f) used.Add(Path.GetDirectoryName(f));
            if (Process.GetProcessesByName("RobloxPlayerBeta").Length > used.Count) return; // a client's folder is unknown: delete nothing
            try
            {
                foreach (var d in new DirectoryInfo(VersionsDir).GetDirectories("version-*"))
                    if (!string.Equals(d.FullName, keep, StringComparison.OrdinalIgnoreCase) && !used.Contains(d.FullName))
                        try { d.Delete(true); Program.Logger.Info("Removed old Roblox " + d.Name); } catch { }
            }
            catch { }
        }

        // ---------- links (roblox-player: and roblox:) ----------

        static readonly string[] Protocols = { "roblox-player", "roblox" };
        static string Command => $"\"{Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "Spawnline.exe")}\" --player \"%1\"";

        internal static bool IsOurs(string cmd) => (cmd ?? "").IndexOf("--player", StringComparison.OrdinalIgnoreCase) >= 0 && (cmd ?? "").IndexOf("Spawnline.exe", StringComparison.OrdinalIgnoreCase) >= 0;

        /// <summary>Makes Spawnline open Roblox links; remembers each protocol's previous command once (ini LauncherPrev_&lt;protocol&gt;).</summary>
        public static void Register()
        {
            string icon = InstalledFolder() is string f ? Path.Combine(f, "RobloxPlayerBeta.exe") : Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "Spawnline.exe");
            foreach (var proto in Protocols)
            {
                try
                {
                    using (var k = Registry.CurrentUser.CreateSubKey(@"Software\Classes\" + proto))
                    {
                        string cur = null;
                        using (var c = k.OpenSubKey(@"shell\open\command")) cur = c?.GetValue("") as string;
                        cur = cur ?? Registry.ClassesRoot.OpenSubKey(proto + @"\shell\open\command")?.GetValue("") as string;
                        if (ClientSettingsPatcher.IsPlayer(cur) && AccountManager.General.Exists("BrowserHandlerOriginal")) cur = AccountManager.General.Get<string>("BrowserHandlerOriginal"); // the old browser swap was on
                        if (!IsOurs(cur) && !string.IsNullOrEmpty(cur) && !ClientSettingsPatcher.IsPlayer(cur)) AccountManager.General.Set("LauncherPrev_" + proto, cur);
                        if (IsOurs(cur) && cur == Command) continue;
                        k.SetValue("", "URL: Roblox Protocol");
                        k.SetValue("URL Protocol", "");
                        using (var i = k.CreateSubKey("DefaultIcon")) i.SetValue("", icon);
                        using (var c = k.CreateSubKey(@"shell\open\command")) c.SetValue("", Command);
                        Program.Logger.Info($"Spawnline now opens {proto}: links");
                    }
                }
                catch (Exception x) { Program.Logger.Warn($"Register {proto}: " + x.Message); }
            }
            try { AccountManager.IniSettings.Save("SpawnlineSettings.ini"); } catch { }
        }

        static bool Registered()
        {
            try { using (var c = Registry.CurrentUser.OpenSubKey(@"Software\Classes\roblox-player\shell\open\command")) return (c?.GetValue("") as string) == Command; }
            catch { return true; }
        }

        /// <summary>Gives the links back to the launcher that had them before (SpawnlineLauncher=false).</summary>
        public static void Unregister()
        {
            foreach (var proto in Protocols)
                try
                {
                    using (var c = Registry.CurrentUser.CreateSubKey(@"Software\Classes\" + proto + @"\shell\open\command"))
                    {
                        if (!IsOurs(c.GetValue("") as string)) continue;
                        string prev = AccountManager.General.Exists("LauncherPrev_" + proto) ? AccountManager.General.Get<string>("LauncherPrev_" + proto) : "";
                        if (prev.Length > 0) c.SetValue("", prev); else Registry.CurrentUser.DeleteSubKeyTree(@"Software\Classes\" + proto, false);
                    }
                }
                catch (Exception x) { Program.Logger.Warn($"Unregister {proto}: " + x.Message); }
        }

        /// <summary>At Spawnline start: take the links (or give them back), then bring Roblox up to date in the background.</summary>
        static System.Windows.Forms.Timer Watch;

        public static void Start()
        {
            if (!Enabled) { Unregister(); return; }
            Register();
            Watch = new System.Windows.Forms.Timer { Interval = 10000 }; // another launcher (Fishstrap, Bloxstrap, Roblox) may take the links back when it runs
            Watch.Tick += (s, e) => { if (Enabled && !Registered()) Register(); };
            Watch.Start();
            Task.Run(async () =>
            {
                try { await EnsureAsync(RobloxChannel.Setting); Register(); } // icon points at the new player
                catch (Exception x) { Program.Logger.Warn("Roblox update: " + x.Message); }
            });
        }
    }
}
