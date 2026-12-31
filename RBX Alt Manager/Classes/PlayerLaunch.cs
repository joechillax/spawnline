using System;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using System.Windows.Forms;
using Pal = RBX_Alt_Manager.AccountManager.Pal;

namespace RBX_Alt_Manager.Classes
{
    /// <summary>Spawnline.exe --player "&lt;roblox link&gt;": what runs when a browser, Discord or a shortcut opens Roblox.
    /// Small window, updates Roblox if needed (RobloxInstaller), starts RobloxPlayerBeta.exe with the link, exits.</summary>
    internal static class PlayerLaunch
    {
        /// <summary>Channel for a link: Spawnline's setting when "Never change channel" is on, else the link's own (empty = production).</summary>
        internal static string ChannelFor(string link, bool neverChange, string setting)
        {
            if (neverChange) return RobloxChannel.Normalize(setting);
            var m = Regex.Match(link ?? "", @"\+channel:([^+]*)", RegexOptions.IgnoreCase);
            return RobloxChannel.Normalize(m.Success ? Uri.UnescapeDataString(m.Groups[1].Value) : "");
        }

        public static void Run(string link)
        {
            Environment.CurrentDirectory = AppDomain.CurrentDomain.BaseDirectory;
            AccountManager.IniSettings = File.Exists("SpawnlineSettings.ini") ? new IniFile("SpawnlineSettings.ini") : new IniFile();
            AccountManager.General = AccountManager.IniSettings.Section("General");
            link = (link ?? "").Trim();
            Program.Logger.Info("Opening Roblox link" + (link.StartsWith("roblox-player:") ? " (game join)" : link.Length == 0 ? " (app)" : ""));

            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            var form = new Form
            {
                Text = "Spawnline", FormBorderStyle = FormBorderStyle.FixedSingle, MaximizeBox = false, MinimizeBox = true,
                StartPosition = FormStartPosition.CenterScreen, ClientSize = new Size(380, 112), BackColor = Pal.Bg, ShowInTaskbar = true, TopMost = true,
                Icon = Program.AppIcon,
            };
            var title = new Label { Text = "Starting Roblox", ForeColor = Pal.Text, Font = new Font("Segoe UI Semibold", 12f), AutoSize = true, Location = new Point(20, 16) };
            var status = new Label { Text = "Checking for updates\u2026", ForeColor = Pal.Sub, Font = new Font("Segoe UI", 9.5f), AutoSize = true, Location = new Point(21, 46) };
            var bar = new ProgressBar { Style = ProgressBarStyle.Marquee, Location = new Point(22, 76), Size = new Size(336, 10) };
            form.Controls.AddRange(new Control[] { title, status, bar });

            form.Shown += async (s, e) =>
            {
                try
                {
                    string channel = ChannelFor(link, RobloxChannel.NeverChange, RobloxChannel.Setting);
                    string player = await RobloxInstaller.EnsureAsync(channel, (text, pct) => form.BeginInvoke((Action)(() =>
                    {
                        status.Text = pct >= 0 ? $"{text}  {pct}%" : text;
                        if (pct >= 0) { bar.Style = ProgressBarStyle.Continuous; bar.Value = Math.Max(0, Math.Min(100, pct)); } else bar.Style = ProgressBarStyle.Marquee;
                    })));
                    status.Text = "Starting Roblox\u2026";
                    await Task.Run(() => { try { ClientSettingsPatcher.PatchSettings(); } catch (Exception x) { Program.Logger.Warn("Client settings: " + x.Message); } });
                    using (var launched = Process.Start(new ProcessStartInfo(player, link.Length > 0 ? link : "--app") { UseShellExecute = false, WorkingDirectory = Path.GetDirectoryName(player) }))
                    {
                        form.Hide();
                        if (launched != null && link.StartsWith("roblox-player:", StringComparison.OrdinalIgnoreCase))
                        {
                            // The player already started. A monitoring failure must never trigger another launch.
                            try
                            {
                                var window = new LaunchWindow();
                                var timer = Stopwatch.StartNew();
                                bool show = !(AccountManager.General.Exists("TileOffscreen") && AccountManager.General.Get<bool>("TileOffscreen"));
                                while (timer.ElapsedMilliseconds < 30000 && !launched.HasExited && !window.Poll(launched.Id, show))
                                    await Task.Delay(100);
                            }
                            catch (Exception e2) { Program.Logger.Warn($"Window monitoring stopped: {e2.GetType().Name}"); }
                        }
                    }
                }
                catch (Exception x)
                {
                    Program.Logger.Error("Opening Roblox: " + x.Message);
                    form.TopMost = false;
                    string prev = AccountManager.General.Exists("LauncherPrev_roblox-player") ? AccountManager.General.Get<string>("LauncherPrev_roblox-player") : "";
                    var m = Regex.Match(prev, "^\\s*\"?([^\"]+?\\.exe)\"?\\s*(.*)$");
                    if (m.Success && File.Exists(m.Groups[1].Value) && !RobloxInstaller.IsOurs(prev)
                        && MessageBox.Show(form, $"Spawnline could not start Roblox:\n{x.Message}\n\nOpen it with your previous Roblox launcher instead?", "Spawnline", MessageBoxButtons.YesNo, MessageBoxIcon.Warning) == DialogResult.Yes)
                        try { Process.Start(new ProcessStartInfo(m.Groups[1].Value, m.Groups[2].Value.Replace("%1", link)) { UseShellExecute = false }); } catch { }
                    else if (!m.Success) MessageBox.Show(form, $"Spawnline could not start Roblox:\n{x.Message}", "Spawnline", MessageBoxButtons.OK, MessageBoxIcon.Error);
                }
                form.Close();
            };
            Application.Run(form);
        }
    }
}
