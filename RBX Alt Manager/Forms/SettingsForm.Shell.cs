using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Linq;
using System.Windows.Forms;
using Pal = RBX_Alt_Manager.AccountManager.Pal;

namespace RBX_Alt_Manager.Forms
{
    // Spawnline layout for the settings window: section list on the left, one card per setting with a toggle or input on the right.
    // The original controls stay the source of truth (their handlers save the settings); the cards only drive and mirror them.
    public partial class SettingsForm
    {
        static int S(float v) => AccountManager.S(v);

        static readonly Dictionary<string, string> Descriptions = new Dictionary<string, string>
        {
            ["AsyncJoinCB"] = "Wait for each account to finish launching before starting the next.",
            ["SavePasswordCB"] = "Keep passwords with the account so you can log in again quickly.",
            ["StartOnPCStartup"] = "Open Spawnline when Windows starts.",
            ["ShuffleLowestServerCB"] = "Random server picks the emptiest server instead of any.",
            ["MultiRobloxCB"] = "Let several Roblox windows run at once.",
            ["AutoCookieRefreshCB"] = "Refresh login cookies on their own. Logs out other sessions of the account.",
            ["MRGLabel"] = "How many games Recent games keeps.",
            ["DelayLabel"] = "Seconds between each account launch.",
            ["EnableDMCB"] = "Show developer tools in menus.",
            ["EnableWSCB"] = "Local web API other programs can use to control Spawnline.",
            ["CleanCacheButton"] = "Delete Roblox's downloaded game files and old logs to free space.",
            ["ForceUpdateButton"] = $"Spawnline {System.Diagnostics.FileVersionInfo.GetVersionInfo(Application.ExecutablePath).FileVersion}. Updates also install by themselves at start.",
            ["PortLabel"] = "Port of the local web API. Changes apply after a restart.",
            ["ERRPCB"] = "Web API calls must send the password below.",
            ["AllowGCCB"] = "Web API may read account cookies. Risky: anyone with access can take the account.",
            ["AllowGACB"] = "Web API may list your accounts.",
            ["AllowLACB"] = "Web API may launch accounts.",
            ["AllowAECB"] = "Web API may change aliases and descriptions.",
            ["AllowExternalConnectionsCB"] = "Accept web API calls from other PCs, not only this one.",
            ["WSPWLabel"] = "6 characters or more. Do not reuse a real password.",
            ["AutoRejoinCB"] = "When a Roblox client crashes, is kicked or loses connection (30 s), join the same game again. Closing a window yourself never rejoins.",
            ["TileOffscreenCB"] = "Tile with Roblox's own minimum window size. Windows may go past the screen edge instead of overlapping.",
            ["DisableImagesCB"] = "Skip game and server thumbnails to use less memory.",
            ["AltSaverCB"] = "Mutes background clients. After at least 30 seconds and two checks with a game window, background clients use low priority, efficiency mode and memory trimming.",
            ["FastLaunchCB"] = "Start the Roblox app directly instead of through your Roblox launcher. A few seconds faster per account. Falls back to the normal launch if it fails.",
            ["FastBrowserLaunchCB"] = "Play on roblox.com opens the Roblox app right away, so the site never switches to playing in the browser. Works while Spawnline is open.",
            ["SmoothFlagsCB"] = "Lowest textures, no grass, no anti-aliasing, simpler far-away parts. Only flags Roblox still allows. Applies to clients started after.",
            ["ServerPickButton"] = "Which server the Random button joins.",
            ["GroupJoinButton"] = "Random server with several accounts: each picks its own, all join one server, or each joins a different one.",
            ["WebhookLabel"] = "Discord webhook address. Sends disconnects, crashes, failed rejoins and schedule actions. Empty = off.",
            ["DiscordTestButton"] = "Send a test message to the webhook above.",
            ["ScheduleTimeLabel"] = "Daily launch time, like 18:30. Empty = off.",
            ["ScheduleGroupLabel"] = "Group launched at that time. Each account joins its saved game, else the default game.",
            ["CloseAfterLabel"] = "Close clients Spawnline launched after this many hours. 0 = never.",
            ["CloseActionButton"] = "What the X button does. In the background, Multi Roblox, Auto Rejoin and the Roblox launcher keep working. Click to change.",
            ["ClaudeControlCB"] = "Let an AI app (Claude, Cursor, VS Code, Codex...) control Spawnline through its MCP server (local only). Shows what it can do first.",
            ["PresenceCB"] = "Show online / in game status on the cards.",
            ["PresenceUpdateLabel"] = "Minutes between status refreshes.",
            ["UnlockFPSCB"] = "Set Roblox's own frame rate limit before each launch.",
            ["FPSCapLabel"] = "FPS limit when unlocked.",
            ["OverrideWithCustomCB"] = "Use your own ClientAppSettings.json file.",
            ["HideNamesCB"] = "Show aliases instead of usernames on the cards, for streaming or screenshots.",
            ["LowGraphicsCB"] = "Lowest graphics for every Roblox window: less CPU, GPU and memory with many accounts. Applies to clients started after.",
        };

        private void BuildSkin()
        {
            SuspendLayout();
            // Hidden here: updates are off, encryption is always Default, no Multi Roblox alert.
            var dead = new HashSet<Control> { ShuffleLowestServerCB, DisableAgingAlertCB, RegionFormatLabel, RegionFormatTB, AutoUpdateCB, HideMRobloxCB, EncryptionSelectionButton, RSLabel, AllowGCCB, AllowGACB, AllowLACB, AllowAECB }; // web API methods are always allowed

            BackColor = Pal.Bg;
            MinimumSize = Size.Empty; MaximumSize = Size.Empty;
            FormBorderStyle = FormBorderStyle.Sizable; MaximizeBox = false; MinimizeBox = false; // a greyed-out max button looks broken
            Controls.Remove(SettingsTC);
            ClientSize = new Size(S(720), S(640));
            MinimumSize = new Size(S(600), S(420));

            var content = new Panel { Dock = DockStyle.Fill, AutoScroll = true, BackColor = Pal.Bg, Padding = new Padding(S(26), S(22), S(26), S(22)) };
            var side = new Panel { Dock = DockStyle.Left, Width = S(190), BackColor = Pal.Side, Padding = new Padding(S(12), S(20), S(12), S(12)) };
            side.Paint += (s, e) => { using (var p = new Pen(Pal.Line)) e.Graphics.DrawLine(p, side.Width - 1, 0, side.Width - 1, side.Height); };
            var navFlow = new FlowLayoutPanel { Dock = DockStyle.Fill, FlowDirection = FlowDirection.TopDown, WrapContents = false, BackColor = Pal.Side };
            navFlow.Controls.Add(new Label { Text = "Settings", Font = AccountManager.FontBrand, ForeColor = Pal.Text, AutoSize = true, Margin = new Padding(S(6), 0, 0, S(14)) });
            side.Controls.Add(navFlow);

            // Claude control (MCP): local API in Classes/ControlServer.cs
            var claude = new CheckBox { Name = "ClaudeControlCB", Text = "Allow AI app control (MCP)", Checked = AccountManager.General.Exists("ClaudeControl") && AccountManager.General.Get<bool>("ClaudeControl") };
            bool claudeReverting = false;
            claude.CheckedChanged += (s, e) =>
            {
                if (claudeReverting) return;
                if (claude.Checked)
                {
                    bool ok = MessageBox.Show("AI app control (MCP) lets an AI assistant on this PC run Spawnline for you:\n\n" +
                        "\u2022 see your account names, status and settings, and take screenshots of Spawnline windows\n" +
                        "\u2022 press buttons, change settings, select, reorder and launch accounts\n" +
                        "\u2022 read Spawnline's log\n\n" +
                        "It listens on localhost only and needs the token file in the Spawnline folder. Any program that can read that file can do the same.\n\n" +
                        "Only turn it on while you use it, and only with an assistant you trust. Continue?", "AI app control", MessageBoxButtons.YesNo, MessageBoxIcon.Warning) == DialogResult.Yes;
                    if (!ok) { claudeReverting = true; claude.Checked = false; claudeReverting = false; return; }
                }
                AccountManager.General.Set("ClaudeControl", claude.Checked ? "true" : "false");
                try { Classes.ControlServer.Sync(); }
                catch (Exception x) { MessageBox.Show(x.Message, "AI app control", MessageBoxButtons.OK, MessageBoxIcon.Warning); }
            };
            DevSettingsLayoutPanel.Controls.Add(claude);
            DevSettingsLayoutPanel.Controls.SetChildIndex(claude, 0);

            // Roblox tweaks (Classes/RobloxTweaks.cs)
            bool lowReverting = false;
            var low = new CheckBox { Name = "LowGraphicsCB", Text = "Low graphics", Checked = AccountManager.General.Exists("LowGraphics") && AccountManager.General.Get<bool>("LowGraphics") };
            low.CheckedChanged += (s, e) =>
            {
                if (lowReverting) return;
                try { Classes.RobloxTweaks.SetLowGraphics(low.Checked); }
                catch (Exception x) { MessageBox.Show(x.Message, "Low graphics", MessageBoxButtons.OK, MessageBoxIcon.Warning); lowReverting = true; low.Checked = !low.Checked; lowReverting = false; } // the switch shows what is really applied
            };
            var clean = new Button { Name = "CleanCacheButton", Text = "Clean Roblox cache" };
            clean.Click += (s, e) =>
            {
                (int n, long bytes, bool partial) r;
                try { r = Classes.RobloxTweaks.CleanCache(); } catch (Exception x) { MessageBox.Show(x.Message, "Clean Roblox cache", MessageBoxButtons.OK, MessageBoxIcon.Warning); return; }
                var (n, bytes, partial) = r;
                MessageBox.Show((n == 0 ? (partial ? "No old logs to clean." : "Nothing to clean.") : $"Removed {n} files ({bytes / 1048576.0:0.#} MB).") + (partial ? "\n\nRoblox is open, so the game cache was left alone. Close all Roblox windows to clean it too." : ""), "Clean Roblox cache", MessageBoxButtons.OK, MessageBoxIcon.Information);
            };
            // the main-window checkbox is hidden, so this setting gets a row here
            var hideNames = new CheckBox { Name = "HideNamesCB", Text = "Hide usernames", Checked = AccountManager.Instance.HideUsernamesCheckbox.Checked };
            hideNames.CheckedChanged += (s, e) => { AccountManager.Instance.HideUsernamesCheckbox.Checked = hideNames.Checked; AccountManager.Instance.AccountsView.Invalidate(); };
            SettingsLayoutPanel.Controls.Add(hideNames);
            var rejoin = new CheckBox { Name = "AutoRejoinCB", Text = "Auto rejoin", Checked = Classes.AutoRejoin.On };
            rejoin.CheckedChanged += (s, e) => AccountManager.General.Set("AutoRejoin", rejoin.Checked ? "true" : "false");
            SettingsLayoutPanel.Controls.Add(rejoin);
            MiscellaneousFlowPanel.Controls.Add(low);
            var tileOff = new CheckBox { Name = "TileOffscreenCB", Text = "Tiles may go off screen", Checked = AccountManager.General.Exists("TileOffscreen") && AccountManager.General.Get<bool>("TileOffscreen") };
            tileOff.CheckedChanged += (s, e) => AccountManager.General.Set("TileOffscreen", tileOff.Checked ? "true" : "false");
            MiscellaneousFlowPanel.Controls.Add(tileOff);
            MiscellaneousFlowPanel.Controls.Add(clean);
            MiscellaneousFlowPanel.Controls.SetChildIndex(ForceUpdateButton, MiscellaneousFlowPanel.Controls.Count - 1);

            // join modes: a button that shows the current choice and steps to the next one
            ShellButton Cycle(string name, string title, string key, string fallback, params (string Key, string Text)[] options)
            {
                string Current() => AccountManager.General.Exists(key) ? AccountManager.General.Get<string>(key) : fallback;
                var b = new ShellButton { Name = name, Tag = title, Kind = ShellButton.Style.Secondary };
                void Show() => b.Text = (options.FirstOrDefault(o => o.Key == Current()).Text ?? options[0].Text);
                b.Click += (s, e) =>
                {
                    int i = Array.FindIndex(options, o => o.Key == Current());
                    AccountManager.General.Set(key, options[(i + 1) % options.Length].Key);
                    Show(); b.Invalidate();
                };
                Show();
                return b;
            }
            SettingsLayoutPanel.Controls.Add(Cycle("ServerPickButton", "Random server", "ServerPick", Utilities.ServerPick, ("any", "Any"), ("fewest", "Fewest players"), ("ping", "Best ping")));
            SettingsLayoutPanel.Controls.Add(Cycle("CloseActionButton", "When you close Spawnline", "CloseAction", "ask", ("ask", "Ask every time"), ("tray", "Run in background"), ("exit", "Close completely"))); // the X button (AccountManager.CloseChoice)
            SettingsLayoutPanel.Controls.Add(Cycle("GroupJoinButton", "Several accounts", "GroupJoin", "own", ("own", "Each own"), ("together", "Together"), ("spread", "Spread out")));

            CheckBox Toggle(string name, string text, string key, Action<bool> after = null)
            {
                var cb = new CheckBox { Name = name, Text = text, Checked = AccountManager.General.Exists(key) && AccountManager.General.Get<bool>(key) };
                cb.CheckedChanged += (s, e) => { AccountManager.General.Set(key, cb.Checked ? "true" : "false"); after?.Invoke(cb.Checked); };
                return cb;
            }
            var perf = new FlowLayoutPanel();
            perf.Controls.Add(Toggle("AltSaverCB", "Alt saver", "AltSaver"));
            if (!Classes.RobloxInstaller.Enabled) perf.Controls.Add(Toggle("FastLaunchCB", "Fast launch", "FastLaunch")); // Spawnline's launcher always starts Roblox directly
            if (!Classes.RobloxInstaller.Enabled) perf.Controls.Add(Toggle("FastBrowserLaunchCB", "Always open the Roblox app", "FastBrowserLaunch", on => { AccountManager.IniSettings.Save("SpawnlineSettings.ini"); Classes.BrowserLaunch.Apply(); }));
            perf.Controls.Add(Toggle("SmoothFlagsCB", "Smoother game", "SmoothFlags", on => { try { Classes.ClientSettingsPatcher.PatchSettings(); } catch { } }));

            var alerts = new FlowLayoutPanel();
            TextBox Text(string key) => new TextBox { Text = AccountManager.General.Exists(key) ? AccountManager.General.Get<string>(key) : "" };
            var hook = Text("DiscordWebhook");
            hook.Leave += (s, e) =>
            {
                if (!Classes.Alerts.IsValid(hook.Text)) { MessageBox.Show("That is not a Discord webhook address (https://discord.com/api/webhooks/...).", "Discord alerts", MessageBoxButtons.OK, MessageBoxIcon.Warning); return; }
                AccountManager.General.Set("DiscordWebhook", hook.Text.Trim());
            };
            alerts.Controls.Add(new Label { Name = "WebhookLabel", Text = "Discord alerts" }); alerts.Controls.Add(hook);
            var test = new Button { Name = "DiscordTestButton", Text = "Test alert" };
            test.Click += async (s, e) =>
            {
                string err = await Classes.Alerts.SendAsync("Test from Spawnline. Alerts work.", hook.Text.Trim());
                MessageBox.Show(err ?? "Sent. Check your Discord channel.", "Discord alerts", MessageBoxButtons.OK, err == null ? MessageBoxIcon.Information : MessageBoxIcon.Warning);
            };
            alerts.Controls.Add(test);
            var time = Text("ScheduleTime");
            time.Leave += (s, e) =>
            {
                string t = time.Text.Trim();
                if (t.Length > 0 && !TimeSpan.TryParseExact(t, @"h\:mm", null, out _)) { MessageBox.Show("Write the time like 18:30.", "Schedule", MessageBoxButtons.OK, MessageBoxIcon.Warning); return; }
                if (t.Length == 4) t = "0" + t;
                time.Text = t; AccountManager.General.Set("ScheduleTime", t);
            };
            alerts.Controls.Add(new Label { Name = "ScheduleTimeLabel", Text = "Daily launch" }); alerts.Controls.Add(time);
            var grp = Text("ScheduleGroup");
            grp.Leave += (s, e) => AccountManager.General.Set("ScheduleGroup", grp.Text.Trim());
            alerts.Controls.Add(new Label { Name = "ScheduleGroupLabel", Text = "Launch group" }); alerts.Controls.Add(grp);
            var close = new NumericUpDown { Minimum = 0, Maximum = 72, Value = AccountManager.General.Exists("CloseAfterHours") ? Math.Max(0, Math.Min(72, AccountManager.General.Get<int>("CloseAfterHours"))) : 0 };
            close.ValueChanged += (s, e) => AccountManager.General.Set("CloseAfterHours", close.Value.ToString());
            alerts.Controls.Add(new Label { Name = "CloseAfterLabel", Text = "Close after (hours)" }); alerts.Controls.Add(close);

            var watch = new FlowLayoutPanel(); // rows come from the watcher, which owns these controls
            var scripts = new FlowLayoutPanel(); // rows built by ScriptRows below
            FlowLayoutPanel scriptsPage = null;
            var scriptRows = new List<SettingRow>();
            var sections = new (string Icon, string Name, string Sub, FlowLayoutPanel Source)[]
            {
                ("", "General", "Launching, accounts and Multi Roblox.", SettingsLayoutPanel),
                ("", "Roblox", "Status updates, FPS and client settings.", MiscellaneousFlowPanel),
("\uE945", "Performance", "Lighter Roblox clients when you run many.", perf),
                ("\uEA8F", "Alerts and schedule", "Discord messages and timed launches.", alerts),
                ("\uE7B3", "Watcher", "Close Roblox clients that crash, freeze or land in the wrong place.", watch),
                ("\uE895", "Auto Rejoin", "Rejoin Roblox by itself when a client crashes or disconnects.", scripts),
                                ("", "Developer", "Local web API for scripts and other tools.", DevSettingsLayoutPanel),
            };
            var navButtons = new List<ShellButton>();
            var pages = new List<Control>();

            foreach (var sec in sections)
            {
                var page = new FlowLayoutPanel { FlowDirection = FlowDirection.TopDown, WrapContents = false, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, BackColor = Pal.Bg, Dock = DockStyle.Top, Visible = false, Padding = new Padding(0, 0, 0, S(28)) };
                page.Controls.Add(new Label { Text = sec.Name, Font = AccountManager.FontTitle, ForeColor = Pal.Text, AutoSize = true, Margin = new Padding(0, 0, 0, S(2)) });
                page.Controls.Add(new Label { Text = sec.Sub, Font = AccountManager.FontBody, ForeColor = Pal.Sub, AutoSize = true, Margin = new Padding(S(2), 0, 0, S(16)) });

                var items = sec.Source.Controls.Cast<Control>().ToList();
                for (int i = 0; i < items.Count; i++)
                {
                    var c = items[i];
                    if (dead.Contains(c)) continue;
                    if (c is CheckBox cb) page.Controls.Add(new SettingRow(cb.Text, Describe(cb), cb));
                    else if (c is ShellButton cyc) page.Controls.Add(new SettingRow((string)cyc.Tag, Describe(cyc), cyc));
                    else if (c is Label lb && i + 1 < items.Count && (items[i + 1] is NumericUpDown || items[i + 1] is TextBox))
                        page.Controls.Add(new SettingRow(lb.Text, Describe(lb), items[++i]));
                    else if (c is Button bt)
                    {
                        var (title, verb) = bt == ForceUpdateButton ? ("Updates", "Check now") : bt.Name == "CleanCacheButton" ? ("Roblox cache", "Clean") : bt.Name == "DiscordTestButton" ? ("Test alert", "Send") : (bt.Text, "Run");
                        var b = new ShellButton { Text = verb, Kind = ShellButton.Style.Secondary };
                        b.Click += (s, e) => typeof(Button).GetMethod("OnClick", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance).Invoke(bt, new object[] { EventArgs.Empty }); // PerformClick ignores hidden buttons, and the original is hidden
                        page.Controls.Add(new SettingRow(title, Describe(bt), b));
                    }
                }

                if (sec.Source == MiscellaneousFlowPanel) foreach (var r in ChannelRows()) page.Controls.Add(r);

                if (sec.Source == DevSettingsLayoutPanel) page.Controls.Add(McpRow());

                if (sec.Source == scripts) { scriptsPage = page; foreach (var r in ScriptSettingRows()) page.Controls.Add(r); }

                if (sec.Source == watch)
                    foreach (var w in AccountManager.Instance.WatcherRows) page.Controls.Add(new SettingRow(w.Title, w.Desc, w.Input));

                if (sec.Source == SettingsLayoutPanel)
                    page.Controls.Add(new SettingRow("About Spawnline", "Based on Roblox Account Manager (RAM) by ic3w0lf22, GPL-3.0. Fixed and upgraded by @joechillax.", null));
                pages.Add(page);
                content.Controls.Add(page);

                var nav = new ShellButton { Icon = sec.Icon, Text = sec.Name, Size = new Size(S(164), S(36)), Kind = ShellButton.Style.Nav, Align = ContentAlignment.MiddleLeft, Margin = new Padding(0, 0, 0, S(4)) };
                int index = pages.Count - 1;
                nav.Click += (s, e) => Show(index);
                navButtons.Add(nav);
                navFlow.Controls.Add(nav);
            }


            void Show(int index)
            {
                for (int i = 0; i < pages.Count; i++) { pages[i].Visible = i == index; navButtons[i].Active = i == index; navButtons[i].Invalidate(); }
                if (pages[index] == scriptsPage) RefreshScriptRows(); // pick up scripts added to the folder meanwhile
                content.AutoScrollPosition = Point.Empty;
                FitRows();
            }

            void FitRows()
            {
                int w = content.ClientSize.Width - content.Padding.Horizontal;
                foreach (var page in pages) foreach (Control c in page.Controls) if (c is SettingRow r) r.Width = w;
            }

            content.Resize += (s, e) => FitRows();

            void RefreshScriptRows()
            {
                foreach (var r in scriptRows) { scriptsPage.Controls.Remove(r); r.Dispose(); }
                scriptRows.Clear();
                foreach (var sc in Classes.RejoinScripts.List()) scriptRows.Add(ScriptRow(sc.Name));
                foreach (var r in scriptRows) scriptsPage.Controls.Add(r);
                FitRows();
            }
            content.HandleCreated += (s, e) => SetWindowTheme(content.Handle, "DarkMode_Explorer", null);
            Controls.Add(content);
            Controls.Add(side);
            Show(0);
            ResumeLayout(true);
        }

        // ---------- Roblox channel (Roblox page) ----------

        // "Connect AI apps": adds Spawnline's MCP server to the AI apps found on this PC (Classes/McpClients.cs)
        SettingRow McpRow()
        {
            var connect = new ShellButton { Name = "McpConnectButton", Text = "Connect", Kind = ShellButton.Style.Secondary };
            var row = new SettingRow("Connect AI apps", "Adds Spawnline's MCP server to Claude Code, Claude Desktop, Cursor, VS Code, Windsurf, Codex, Gemini CLI or LM Studio. Needs Python. Restart the app afterwards.", connect);
            connect.Click += (s, e) =>
            {
                var m = McpMenu = new ContextMenuStrip(); // a field, so the control API's menu route finds it
                foreach (var app in Classes.McpClients.Apps())
                {
                    var it = new ToolStripMenuItem(app.Name + (app.Connected ? " (connected)" : app.Installed ? "" : " (not found)")) { Checked = app.Connected, Enabled = app.Installed };
                    it.Click += (s2, e2) =>
                    {
                        try { Classes.McpClients.Connect(app); row.SetDescription($"Added to {app.Name}. Restart {app.Name}, then turn on \"Allow AI app control\" above."); }
                        catch (Exception x) { MessageBox.Show(x.Message, "Connect AI apps", MessageBoxButtons.OK, MessageBoxIcon.Warning); }
                    };
                    m.Items.Add(it);
                }
                m.Items.Add(new ToolStripSeparator());
                var copy = new ToolStripMenuItem("Copy settings for another app");
                copy.Click += (s2, e2) => { try { Clipboard.SetText(Classes.McpClients.ConfigText()); row.SetDescription("Copied. Paste it into your app's MCP settings file."); } catch (Exception x) { MessageBox.Show(x.Message, "Connect AI apps"); } };
                m.Items.Add(copy);
                m.Show(connect, new Point(0, connect.Height));
            };
            return row;
        }
        ContextMenuStrip McpMenu;

        IEnumerable<SettingRow> ChannelRows()
        {
            var info = new SettingRow("Channel version", "Loading\u2026", null);
            void Refresh()
            {
                string ch = Classes.RobloxChannel.Setting;
                info.SetDescription("Loading\u2026");
                System.Threading.Tasks.Task.Run(async () =>
                {
                    string text;
                    try
                    {
                        var (v, g, t) = await Classes.RobloxChannel.InfoAsync(ch);
                        text = $"Version {v}  \u00b7  {g}" + (t.HasValue ? $"  \u00b7  {t.Value:g}" : "");
                    }
                    catch (Exception x) { text = $"Could not read channel '{ch}': {x.Message}"; }
                    if (info.IsHandleCreated && !info.IsDisposed) info.BeginInvoke((Action)(() => info.SetDescription(text)));
                });
            }
            info.HandleCreated += (s, e) => Refresh();

            var channel = new TextBox { Name = "RobloxChannelBox", Text = Classes.RobloxChannel.Setting };
            channel.Leave += (s, e) =>
            {
                string c = Classes.RobloxChannel.Normalize(channel.Text);
                if (!Classes.RobloxChannel.Valid(c)) { MessageBox.Show("A channel name has only letters, numbers, - and _.", "Roblox channel", MessageBoxButtons.OK, MessageBoxIcon.Warning); channel.Text = Classes.RobloxChannel.Setting; return; }
                channel.Text = c;
                if (c == Classes.RobloxChannel.Setting) return;
                AccountManager.General.Set("RobloxChannel", c);
                AccountManager.IniSettings.Save("SpawnlineSettings.ini");
                Classes.BrowserLaunch.Apply();
                Refresh();
            };
            yield return new SettingRow("Roblox channel", "Which Roblox build Spawnline's launches ask for. Keep production unless you joined a Roblox beta.", channel);

            var never = new CheckBox { Checked = Classes.RobloxChannel.NeverChange };
            never.CheckedChanged += (s, e) => { AccountManager.General.Set("RobloxChannelNeverChange", never.Checked ? "true" : "false"); AccountManager.IniSettings.Save("SpawnlineSettings.ini"); Classes.BrowserLaunch.Apply(); };
            yield return new SettingRow("Never change channel", "Always launch with the channel above, even if Roblox moves an account to another one. Off: each account uses the channel Roblox gives it.", never);

            yield return info;

            var update = new ShellButton { Name = "RobloxUpdateButton", Text = "Update now", Kind = ShellButton.Style.Secondary };
            string Installed() => Classes.RobloxInstaller.InstalledVersion is string v && v.Length > 0 ? $"Installed: {v}." : "Not installed yet: Spawnline downloads it before the next launch.";
            var launcher = new SettingRow("Roblox launcher", "Spawnline installs and updates Roblox itself and opens every Roblox link (Play on roblox.com, Discord, shortcuts). " + Installed(), update);
            update.Click += async (s, e) =>
            {
                update.Enabled = false;
                try
                {
                    await System.Threading.Tasks.Task.Run(() => Classes.RobloxInstaller.EnsureAsync(Classes.RobloxChannel.Setting, (t, p) =>
                    { if (launcher.IsHandleCreated) launcher.BeginInvoke((Action)(() => launcher.SetDescription(p >= 0 ? $"{t} {p}%" : t))); }));
                    Classes.RobloxInstaller.Register();
                    launcher.SetDescription("Up to date. " + Installed());
                }
                catch (Exception x) { launcher.SetDescription("Update failed: " + x.Message); }
                update.Enabled = true; update.Invalidate();
            };
            if (Classes.RobloxInstaller.Enabled) yield return launcher;
        }

        // ---------- Auto Rejoin Scripts page ----------

        static bool Flag(string key, bool fallback) => AccountManager.General.Exists(key) ? AccountManager.General.Get<bool>(key) : fallback;

        IEnumerable<SettingRow> ScriptSettingRows()
        {
            var on = new CheckBox { Checked = Classes.RejoinScripts.On };
            bool syncing = false;
            on.CheckedChanged += (s, e) =>
            {
                if (syncing) return;
                if (!Classes.RejoinScripts.SetMaster(on.Checked)) { syncing = true; on.Checked = false; syncing = false; } // declined the warning
            };
            Action follow = () => { if (on.Checked != Classes.RejoinScripts.On) { syncing = true; on.Checked = Classes.RejoinScripts.On; syncing = false; } }; // the main window switch
            Classes.RejoinScripts.MasterChanged += follow;
            on.Disposed += (s, e) => Classes.RejoinScripts.MasterChanged -= follow;
            yield return new SettingRow("Auto Rejoin", "Same as the Auto Rejoin switch in the main window. Off stops every script; on starts the scripts turned on below.", on);

            var python = new TextBox { Text = AccountManager.General.Exists("PythonPath") ? AccountManager.General.Get<string>("PythonPath") : "" };
            python.Leave += (s, e) => { AccountManager.General.Set("PythonPath", python.Text.Trim().Trim('"')); AccountManager.IniSettings.Save("SpawnlineSettings.ini"); };
            string found = AccountManager.General.Exists("PythonPath") && AccountManager.General.Get<string>("PythonPath").Trim().Length > 0 ? null : Classes.RejoinScripts.Python();
            yield return new SettingRow("Python path", found != null ? "Full path to python.exe. Leave empty to use the Python found on this PC." : "Full path to python.exe. No Python found: install it from python.org.", python);
            if (found != null) python.HandleCreated += (s, e) => SendMessage(python.Handle, 0x1501, (IntPtr)1, found); // EM_SETCUEBANNER: shows the found path while empty

            CheckBox Box(string key, bool fallback)
            {
                var cb = new CheckBox { Checked = Flag(key, fallback) };
                cb.CheckedChanged += (s, e) => { AccountManager.General.Set(key, cb.Checked ? "true" : "false"); AccountManager.IniSettings.Save("SpawnlineSettings.ini"); };
                return cb;
            }
            yield return new SettingRow("Start scripts when Spawnline opens", "Scripts that are on start by themselves.", Box("RejoinAutoStart", true));
            yield return new SettingRow("Restart a crashed script", "Start it again 5 s after it crashes.", Box("RejoinRestart", true));

            var max = new NumericUpDown { Minimum = 0, Maximum = 60, Value = Math.Max(0, Math.Min(60, Classes.RejoinScripts.MaxRestartsPerHour)) };
            max.ValueChanged += (s, e) => { AccountManager.General.Set("RejoinMaxRestarts", max.Value.ToString()); AccountManager.IniSettings.Save("SpawnlineSettings.ini"); };
            yield return new SettingRow("Restarts per hour", "After this many restarts in an hour, a crashed script stays stopped.", max);

            var open = new ShellButton { Text = "Open", Kind = ShellButton.Style.Secondary };
            open.Click += (s, e) => { try { System.IO.Directory.CreateDirectory(Classes.RejoinScripts.Folder); System.Diagnostics.Process.Start("explorer.exe", "\"" + Classes.RejoinScripts.Folder + "\""); } catch { } };
            yield return new SettingRow("Scripts folder", "Add .py files here. README.md lists the API; the examples show how to rejoin.", open);
        }

        static string ScriptStatus(Classes.RejoinScripts.Script s)
        {
            string state = s.Status == Classes.RejoinScripts.State.Running ? $"Running since {s.Started:HH:mm} (pid {s.Pid})"
                : s.Status == Classes.RejoinScripts.State.Crashed ? $"Crashed (exit code {s.ExitCode})"
                : s.Status == Classes.RejoinScripts.State.Stopped ? "Stopped" : "Not started";
            string last = s.LastLine;
            return last.Length > 0 && !last.StartsWith("---") ? state + " \u00b7 " + (last.Length > 90 ? last.Substring(0, 90) + "\u2026" : last) : state;
        }

        SettingRow ScriptRow(string name)
        {
            var s = Classes.RejoinScripts.List().First(x => x.Name == name);
            var on = new CheckBox { Checked = Classes.RejoinScripts.IsEnabled(name) };
            var row = new SettingRow(name, ScriptStatus(s), on);
            on.CheckedChanged += (o, e) => Classes.RejoinScripts.SetEnabled(name, on.Checked);
            var run = new ShellButton { Name = "Run_" + name, Text = "Run now", Kind = ShellButton.Style.Secondary };
            var log = new ShellButton { Name = "Log_" + name, Text = "Log", Kind = ShellButton.Style.Secondary };
            void Sync()
            {
                bool running = s.Status == Classes.RejoinScripts.State.Running;
                run.Text = running ? "Stop" : "Run now"; run.Invalidate();
                row.SetDescription(ScriptStatus(s));
            }
            run.Click += (o, e) => { if (s.Status == Classes.RejoinScripts.State.Running) Classes.RejoinScripts.Stop(name); else Classes.RejoinScripts.Run(name); };
            log.Click += (o, e) => ScriptLogForm.Open(s);
            row.AddActions(run, log);
            Action<Classes.RejoinScripts.Script> changed = x => { if (x == s && row.IsHandleCreated && !row.IsDisposed) row.BeginInvoke((Action)Sync); };
            Classes.RejoinScripts.Changed += changed;
            row.Disposed += (o, e) => Classes.RejoinScripts.Changed -= changed;
            Sync();
            return row;
        }

        [System.Runtime.InteropServices.DllImport("user32.dll", CharSet = System.Runtime.InteropServices.CharSet.Unicode)]
        static extern IntPtr SendMessage(IntPtr h, int msg, IntPtr w, string l);

        [System.Runtime.InteropServices.DllImport("uxtheme.dll", CharSet = System.Runtime.InteropServices.CharSet.Unicode)]
        static extern int SetWindowTheme(IntPtr hWnd, string app, string idList);

        string Describe(Control c) => Descriptions.TryGetValue(c.Name, out var d) ? d : (Helper.GetToolTip(c) ?? "").Split('\n')[0].Trim();
    }

    // One setting: title and description on the left; a toggle (mirrors a CheckBox) or the original input on the right.
    /// <summary>Live log of one Auto Rejoin Script (what it prints, plus start/stop lines).</summary>
    internal class ScriptLogForm : Form
    {
        static readonly Dictionary<string, ScriptLogForm> Open_ = new Dictionary<string, ScriptLogForm>();
        readonly Classes.RejoinScripts.Script script;
        readonly TextBox box = new TextBox { Multiline = true, ReadOnly = true, ScrollBars = ScrollBars.Vertical, Dock = DockStyle.Fill, BorderStyle = BorderStyle.None, WordWrap = true };
        long shown; // script.Total when last filled

        public static void Open(Classes.RejoinScripts.Script s)
        {
            if (Open_.TryGetValue(s.Name, out var f) && !f.IsDisposed) { f.WindowState = FormWindowState.Normal; f.BringToFront(); f.Activate(); return; }
            Open_[s.Name] = f = new ScriptLogForm(s);
            f.Show();
        }

        ScriptLogForm(Classes.RejoinScripts.Script s)
        {
            script = s;
            Text = s.Name + " log";
            Icon = AccountManager.Instance.Icon;
            Size = new Size(AccountManager.S(720), AccountManager.S(420));
            StartPosition = FormStartPosition.CenterScreen;
            BackColor = Pal.Panel; Padding = new Padding(AccountManager.S(10));
            box.BackColor = Pal.Panel; box.ForeColor = Pal.Text; box.Font = new Font("Consolas", 9.5f);
            Controls.Add(box);
            Action<Classes.RejoinScripts.Script> changed = x => { if (x == script && IsHandleCreated && !IsDisposed) BeginInvoke((Action)Fill); };
            Classes.RejoinScripts.Changed += changed;
            FormClosed += (o, e) => { Classes.RejoinScripts.Changed -= changed; Open_.Remove(script.Name); };
            Load += (o, e) => Fill();
        }

        void Fill()
        {
            string[] lines; long total; lock (script.Log) { lines = script.Log.ToArray(); total = script.Total; }
            long fresh = total - shown;
            if (fresh <= 0) return;
            if (shown == 0 || fresh >= lines.Length || box.Lines.Length > 600) box.Text = string.Join("\r\n", lines); // first fill, or more new lines than kept
            else box.AppendText((box.TextLength > 0 ? "\r\n" : "") + string.Join("\r\n", lines.Skip(lines.Length - (int)fresh)));
            shown = total;
            box.SelectionStart = box.TextLength; box.ScrollToCaret();
        }
    }

    internal class SettingRow : Panel
    {
        static int S(float v) => AccountManager.S(v);
        readonly string title;
        string desc;

        public void SetDescription(string d) { if (d == desc) return; desc = d; FitHeight(); Invalidate(); }

        /// <summary>Buttons left of the toggle (script rows: Run now / Log).</summary>
        public void AddActions(params ShellButton[] buttons)
        {
            int right0 = reserve;
            foreach (var b in buttons) { b.Size = new Size(S(84), S(30)); Controls.Add(b); reserve += b.Width + S(8); }
            void Place() { int x = Width - right0 - S(4); foreach (var b in buttons) { x -= b.Width; b.Location = new Point(x, (Height - b.Height) / 2); x -= S(8); } }
            Resize += (s, e) => Place(); Place();
        }
        public string Title => title;
        public bool IsToggle => check != null;
        public bool On => check?.Checked == true;
        public void Activate() { if (check != null && check.Enabled) check.Checked = !check.Checked; }
        readonly CheckBox check;
        int reserve = S(76); // room kept on the right for the toggle or input
        bool hover;

        void FitHeight()
        {
            if (string.IsNullOrEmpty(desc) || Width < S(100)) return;
            int lines = TextRenderer.MeasureText(desc, AccountManager.FontSmall, new Size(Width - reserve - S(16), 1000), TextFormatFlags.WordBreak).Height;
            int h = S(46) + Math.Max(lines, S(16));
            if (Math.Abs(h - Height) > 1) Height = Math.Max(S(64), h);
        }

        // "Show Account Presence" -> "Show account presence"; names (Roblox) and words with inner capitals (FPS, GetCookie) stay
        static string Sentence(string t) => string.Join(" ", t.Split(' ').Select((w, i) => i == 0 || w.Skip(1).Any(char.IsUpper) || new[] { "Roblox", "Windows", "Claude", "Spawnline", "Nexus" }.Any(w.StartsWith) ? w : w.ToLowerInvariant()));

        public SettingRow(string title, string desc, Control input)
        {
            this.title = Sentence(title.Replace("&&", "&").Replace(" [Less Ram %]", "")); this.desc = desc;
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint | ControlStyles.ResizeRedraw, true);
            BackColor = Pal.Bg;
            Height = S(string.IsNullOrEmpty(desc) ? 52 : 64);
            SizeChanged += (s, e) => FitHeight();
            Margin = new Padding(0, 0, 0, S(8));

            if (input is CheckBox cb)
            {
                check = cb;
                cb.CheckedChanged += (s, e) => Invalidate();
                cb.EnabledChanged += (s, e) => { Cursor = cb.Enabled ? Cursors.Hand : Cursors.Default; Invalidate(); };
                Cursor = cb.Enabled ? Cursors.Hand : Cursors.Default;
                Click += (s, e) => { if (cb.Enabled) cb.Checked = !cb.Checked; };
                MouseEnter += (s, e) => { hover = true; Invalidate(); };
                MouseLeave += (s, e) => { hover = false; Invalidate(); };
            }
            else if (input == null) reserve = S(16); // text only: an explanation row
            else if (input is ShellButton sb) // an action row: the button sits where other rows keep their value
            {
                sb.Size = new Size(S(sb.Tag is string ? 150 : 124), S(34)); reserve = sb.Width + S(30); // mode buttons show their choice ("Fewest players")
                Controls.Add(sb);
                Resize += (s, e) => sb.Location = new Point(Width - sb.Width - S(14), (Height - sb.Height) / 2);
            }
            else
            {
                var host = new RoundBox { Outer = Pal.Card, Size = new Size(input is TextBox ? S(220) : S(124), S(34)), Anchor = AnchorStyles.Right | AnchorStyles.Top };
                input.Parent = host;
                reserve = host.Width + S(30);
                input.Font = AccountManager.FontBody;
                input.BackColor = Pal.Panel; input.ForeColor = Pal.Text;
                if (input is TextBox tb) tb.BorderStyle = BorderStyle.None;
                input.Location = new Point(S(10), S(8)); input.Width = host.Width - S(18);
                input.Anchor = AnchorStyles.Left | AnchorStyles.Right | AnchorStyles.Top;
                if (input is NumericUpDown nu) // own - / + buttons: the native spinner is white and tiny
                {
                    nu.BorderStyle = BorderStyle.None; nu.TextAlign = HorizontalAlignment.Center;
                    int spin = nu.Controls[0].Width; nu.Controls[0].Visible = false;
                    nu.Anchor = AnchorStyles.Left | AnchorStyles.Top;
                    nu.Location = new Point(S(34), S(8)); nu.Width = host.Width - S(68) + spin; // the hidden spinner still takes its width: tuck that strip under the + button
                    ShellButton Step(string glyph, int sign, int x)
                    {
                        var b = new ShellButton { Icon = glyph, Text = "", Kind = ShellButton.Style.Nav, Size = new Size(S(28), S(28)), Location = new Point(x, S(3)) };
                        b.Click += (s, e) => { if (nu.Enabled) nu.Value = Math.Max(nu.Minimum, Math.Min(nu.Maximum, nu.Value + sign * nu.Increment)); };
                        return b;
                    }
                    host.Controls.Add(Step("\uE738", -1, S(3)));
                    var plus = Step("\uE710", 1, host.Width - S(36)); plus.Width += S(2); host.Controls.Add(plus); plus.BringToFront(); /* 2 px wider: the edit box edge showed as a dark line */ // covers the strip the hidden spinner leaves
                }
                input.Visible = true;
                Controls.Add(host);
                Resize += (s, e) => host.Location = new Point(Width - host.Width - S(14), (Height - host.Height) / 2);
                input.EnabledChanged += (s, e) => Invalidate();
            }
        }

        bool Live => check?.Enabled ?? Controls.Cast<Control>().All(c => c.Controls.Cast<Control>().All(i => i.Enabled));

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            var r = new Rectangle(0, 0, Width - 1, Height - 1);
            using (var path = AccountManager.RoundRect(r, S(10)))
            {
                using (var b = new SolidBrush(hover && Live ? Pal.CardHover : Pal.Card)) g.FillPath(b, path);
                using (var p = new Pen(Pal.Line)) g.DrawPath(p, path);
            }

            int right = reserve;
            Color fg = Live ? Pal.Text : Pal.Grey;
            var flags = TextFormatFlags.EndEllipsis | TextFormatFlags.SingleLine | TextFormatFlags.NoPrefix;
            if (string.IsNullOrEmpty(desc))
                TextRenderer.DrawText(g, title, AccountManager.FontBold, new Rectangle(S(16), 0, Width - right - S(16), Height), fg, flags | TextFormatFlags.VerticalCenter);
            else
            {
                TextRenderer.DrawText(g, title, AccountManager.FontBold, new Rectangle(S(16), S(11), Width - right - S(16), S(22)), fg, flags);
                TextRenderer.DrawText(g, desc, AccountManager.FontSmall, new Rectangle(S(16), S(34), Width - right - S(16), Height - S(40)), Pal.Sub, TextFormatFlags.WordBreak | TextFormatFlags.NoPrefix); // wraps to a second line when needed
            }

            if (check == null) return;
            var t = new Rectangle(Width - S(16) - S(44), (Height - S(24)) / 2, S(44), S(24));
            Color track = !Live ? Pal.Line : On ? Pal.Purple : Pal.Panel;
            using (var path = AccountManager.RoundRect(t, t.Height / 2))
            {
                using (var b = new SolidBrush(track)) g.FillPath(b, path);
                if (!On) using (var p = new Pen(Live ? Pal.Grey : Pal.Line)) g.DrawPath(p, path); // a visible outline, so Off reads as a switch, not as disabled
            }
            int d = t.Height - S(8);
            var knob = new Rectangle(On ? t.Right - d - S(4) : t.X + S(4), t.Y + S(4), d, d);
            using (var b = new SolidBrush(Live ? (On ? Color.White : Pal.Sub) : Pal.Grey)) g.FillEllipse(b, knob);
        }
    }
}
