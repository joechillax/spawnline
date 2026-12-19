using Newtonsoft.Json.Linq;
using System;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Reflection;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace RBX_Alt_Manager.Classes
{
    // Auto-update from the private GitHub repo's latest release: runs once at start, before the main window.
    // Publish with publish.ps1 (repo root). The release must carry a "Spawnline.exe" asset and a tag like v1.2.0.
    // Access to the private repo: a read-only token in spawnline-update.token next to the exe.
    internal static class SelfUpdate
    {
        public const string Repo = "joechillax/spawnline"; // set by setup, see publish.ps1
        // Bridge release (2026-12-19, about 3 days): carries the 1.0.0 build under a tag above 1.0.26 so installs from before the version reset update; this build never takes it
        // shortcut: while the bridge is "Latest", 1.0.x installs see no newer release; publish.ps1 copies new builds onto it, delete it after the 3 days
        public const string BridgeTag = "v1.0.27";
        static string Dir => AppDomain.CurrentDomain.BaseDirectory;
        static string Exe => Application.ExecutablePath;

        public static string Status = ""; // last result, for "Check for updates"

        public static Version Current => new Version(FileVersionInfo.GetVersionInfo(Exe).FileVersion);

        /// <summary>True when a newer exe was put in place; the caller restarts.</summary>
        public static bool TryUpdate()
        {
            try { if (File.Exists(Exe + ".old")) File.Delete(Exe + ".old"); } catch { } // left by the last update; only ours: AccountData.json.old is a user backup
            RemoveStaleFiles();
            if (Repo.StartsWith("OWNER/") || File.Exists(Path.Combine(Dir, "noupdate.txt"))) { Status = "Updates are not set up in this build."; return false; }

            string tokenFile = Path.Combine(Dir, "spawnline-update.token");
            string token = File.Exists(tokenFile) ? File.ReadAllText(tokenFile).Trim() : "";

            try
            {
                ServicePointManager.SecurityProtocol |= SecurityProtocolType.Tls12;
                using (var http = Client(token, TimeSpan.FromSeconds(6)))
                {
                    string tag, assetUrl;
                    var res = http.GetAsync($"https://api.github.com/repos/{Repo}/releases/latest").Result;
                    if (res.IsSuccessStatusCode)
                    {
                        var rel = JObject.Parse(res.Content.ReadAsStringAsync().Result);
                        tag = (string)rel["tag_name"] ?? "";
                        assetUrl = (string)rel["assets"]?.FirstOrDefault(a => string.Equals((string)a["name"], "Spawnline.exe", StringComparison.OrdinalIgnoreCase))?["url"];
                    }
                    else if (token.Length == 0) // the API allows 60 calls an hour per address (403 after many starts); the public release page has no such limit
                    {
                        using (var web = Client("", TimeSpan.FromSeconds(6), redirect: false))
                        {
                            var page = web.GetAsync($"https://github.com/{Repo}/releases/latest").Result; // redirects to .../releases/tag/vX.Y.Z
                            string loc = page.Headers.Location?.ToString() ?? "";
                            if (!loc.Contains("/releases/tag/")) { Status = $"GitHub answered HTTP {(int)res.StatusCode}."; Program.Logger.Info("Update check: " + Status); return false; }
                            tag = Uri.UnescapeDataString(loc.Split('?', '#')[0].Substring(loc.Split('?', '#')[0].LastIndexOf('/') + 1));
                            assetUrl = $"https://github.com/{Repo}/releases/download/{tag}/Spawnline.exe";
                        }
                    }
                    else { Status = $"GitHub answered HTTP {(int)res.StatusCode}."; Program.Logger.Info("Update check: " + Status); return false; }
                    if (string.Equals(tag, BridgeTag, StringComparison.OrdinalIgnoreCase)) { Status = $"Spawnline {Current.ToString(3)} is the newest version."; return false; }
                    if (!Version.TryParse(tag.TrimStart('v', 'V'), out var latest)) { Status = $"The latest release tag '{tag}' is not a version number."; Program.Logger.Info("Update check: " + Status); return false; }
                    if (Norm(latest) <= Norm(Current)) { Status = $"Spawnline {Current.ToString(3)} is the newest version."; return false; }
                    if (assetUrl == null) { Status = "The newest release has no Spawnline.exe."; return false; }

                    byte[] data = null; Exception error = null;
                    using (var wait = Splash($"Updating Spawnline to {latest.ToString(3)}…"))
                    {
                        wait.Shown += (s, e) => Task.Run(() => { try { data = Download(assetUrl, token); } catch (Exception x) { error = x; } })
                            .ContinueWith(t => wait.BeginInvoke((Action)wait.Close)); // after Shown the handle exists, so Close always lands
                        wait.ShowDialog();
                    }
                    if (error != null) throw error;
                    if (data == null || data.Length < 1_000_000 || data[0] != 'M' || data[1] != 'Z') throw new Exception("download is not an exe");

                    // a running exe can be renamed but not overwritten
                    string next = Exe + ".new", old = Exe + ".old";
                    File.WriteAllBytes(next, data);
                    if (File.Exists(old)) File.Delete(old);
                    File.Move(Exe, old);
                    try { File.Move(next, Exe); } catch { File.Move(old, Exe); throw; } // never leave the folder without Spawnline.exe
                    Status = $"Updated to {latest.ToString(3)}."; Program.Logger.Info(Status);
                    return true;
                }
            }
            catch (Exception x) { Status = "Update failed: " + x.GetBaseException().Message; Program.Logger.Error(Status); return false; } // never block start-up
        }

        /// <summary>Start the (new) exe once this process has exited.</summary>
        public static void RestartAfterExit()
        {
            Process.Start(new ProcessStartInfo("cmd.exe", $"/c timeout /t 2 /nobreak >nul & start \"\" \"{Exe}\"") { CreateNoWindow = true, UseShellExecute = false, WorkingDirectory = Dir });
            Application.Exit();
        }

        // Files older versions left behind. Only names Spawnline itself shipped: never user data.
        static readonly string[] StaleFiles = { "RBX Alt Manager.exe", "Auto Update.exe", "AU.exe" };

        static void RemoveStaleFiles()
        {
            var files = Directory.GetFiles(Dir, "*.xml", SearchOption.TopDirectoryOnly) // library docs, not needed to run
                .Concat(StaleFiles.Select(f => Path.Combine(Dir, f)).Where(File.Exists));
            foreach (string f in files)
                try { File.Delete(f); Program.Logger.Info("Removed old file " + Path.GetFileName(f)); } catch { }
            try { if (Directory.Exists(Path.Combine(Dir, "Update"))) Directory.Delete(Path.Combine(Dir, "Update"), true); } catch { } // the old RAM updater's download folder
        }

        static Version Norm(Version v) => new Version(v.Major, Math.Max(0, v.Minor), Math.Max(0, v.Build));

        static HttpClient Client(string token, TimeSpan timeout, bool redirect = true)
        {
            var http = new HttpClient(new HttpClientHandler { AllowAutoRedirect = redirect }) { Timeout = timeout };
            http.DefaultRequestHeaders.UserAgent.ParseAdd("Spawnline-Updater");
            if (token.Length > 0) http.DefaultRequestHeaders.Authorization = new System.Net.Http.Headers.AuthenticationHeaderValue("Bearer", token);
            return http;
        }

        // The asset API answers with a redirect to a signed download link, which must be fetched without the token.
        static byte[] Download(string apiUrl, string token)
        {
            using (var http = Client(token, TimeSpan.FromSeconds(30), redirect: false))
            {
                http.DefaultRequestHeaders.Accept.ParseAdd("application/octet-stream");
                var res = http.GetAsync(apiUrl).Result;
                if ((int)res.StatusCode >= 300 && (int)res.StatusCode < 400 && res.Headers.Location != null)
                    using (var plain = new HttpClient { Timeout = TimeSpan.FromSeconds(60) } /* the splash cannot be closed: never hold start-up for minutes */) return plain.GetByteArrayAsync(res.Headers.Location).Result;
                res.EnsureSuccessStatusCode();
                return res.Content.ReadAsByteArrayAsync().Result;
            }
        }

        static Form Splash(string text)
        {
            var f = new Form { FormBorderStyle = FormBorderStyle.None, StartPosition = FormStartPosition.CenterScreen, Size = new Size(360, 90), BackColor = Color.FromArgb(0x1E, 0x1E, 0x2A), ShowInTaskbar = true, Text = "Spawnline", Icon = Program.AppIcon, TopMost = true };
            f.Controls.Add(new Label { Text = text, ForeColor = Color.FromArgb(0xEC, 0xEC, 0xF4), Font = new Font("Segoe UI", 11f), Dock = DockStyle.Fill, TextAlign = ContentAlignment.MiddleCenter });
            f.Controls.Add(new ProgressBar { Style = ProgressBarStyle.Marquee, Dock = DockStyle.Bottom, Height = 6 });
            return f;
        }
    }
}
