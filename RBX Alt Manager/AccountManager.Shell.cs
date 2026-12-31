using BrightIdeasSoftware;
using Newtonsoft.Json.Linq;
using RBX_Alt_Manager.Classes;
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace RBX_Alt_Manager
{
    // Main window layout: sidebar, account cards, detail panel and launch bar.
    // Designer controls stay alive (hidden or moved here) so their handlers keep working.
    public partial class AccountManager
    {
        internal static class Pal
        {
            public static readonly Color Bg = Hex(0x13131B), Side = Hex(0x191923), Panel = Hex(0x1E1E2A), Card = Hex(0x232332), CardHover = Hex(0x29293A),
                Line = Hex(0x2E2E40), Text = Hex(0xECECF4), Sub = Hex(0xA6A6BE), Purple = Hex(0x6A4BD8), PurpleHi = Hex(0x8366F0), PurpleDeep = Hex(0x3A2A8C),
                Cyan = Hex(0x9EE8F0), Green = Hex(0x3DDC84), Amber = Hex(0xF5B942), Grey = Hex(0x7A7A90), Red = Hex(0xFF8A9A), RedBg = Hex(0x3A1E26);

            static Color Hex(int rgb) => Color.FromArgb(255, (rgb >> 16) & 255, (rgb >> 8) & 255, rgb & 255);
        }

        // The app is DPI aware (app1.manifest), so sizes follow the screen scale and the WindowScale setting.
        static readonly float DpiFactor = ScreenDpi() / 96f;
        internal static float UiScale => Program.Scale * DpiFactor; // settings load after type init, so read Scale live
        static float ScreenDpi() { using (var g = Graphics.FromHwnd(IntPtr.Zero)) return g.DpiX; }
        internal static int S(float v) => (int)Math.Round(v * UiScale);

        internal static GraphicsPath RoundRect(RectangleF r, float radius)
        {
            float d = radius * 2;
            var p = new GraphicsPath();
            if (d <= 0) { p.AddRectangle(r); return p; }
            p.AddArc(r.X, r.Y, d, d, 180, 90);
            p.AddArc(r.Right - d, r.Y, d, d, 270, 90);
            p.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
            p.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
            p.CloseFigure();
            return p;
        }

        internal static readonly Font FontTitle = new Font("Segoe UI Semibold", 15f), FontBold = new Font("Segoe UI Semibold", 10f), FontBody = new Font("Segoe UI", 9f),
            FontSmall = new Font("Segoe UI", 9f), FontCaps = new Font("Segoe UI Semibold", 8f), FontBrand = new Font("Segoe UI Semibold", 12f),
            FontIcon = new Font("Segoe MDL2 Assets", 10.5f);

        private enum MultiState { Working, CloseRoblox, Off }

        private bool ShellBuilt, ReallyExit;
        private MultiState CurrentMultiState = MultiState.Off;
        private Panel ShellSide, ShellMain, ShellTop, ShellLaunch, ShellDetail, DetailFields;
        private Label TitleLabel, CountLabel, DetailName, DetailStatus, DetailGroup, DetailLastUsed, DetailHint;
        private TextBox SearchBox;
        private ShellButton StatusCard, ShuffleToggle, JoinButton;
        private AvatarBox DetailAvatar;
        private NotifyIcon Tray;
        private ToolStripMenuItem TrayMulti, TrayStartMin;
        private System.Windows.Forms.Timer StatusTimer;
        private EventWaitHandle ShowSignal;

        internal enum Health { Unknown, Ok, NeedsLogin, Banned }
        internal static readonly Dictionary<long, (Health State, string Note)> AccountHealth = new Dictionary<long, (Health, string)>();
        // open Roblox clients by browser tracker id (Account.TrackerPattern), refreshed every 5 s
        internal static HashSet<string> RunningTrackers = new HashSet<string>();
        internal static bool IsRunning(Account a) => !string.IsNullOrEmpty(a?.BrowserTrackerID) && RunningTrackers.Contains(a.BrowserTrackerID);
        internal static bool IsPlaying(Account a) => a != null && (a.Presence?.userPresenceType == UserPresenceType.InGame || IsRunning(a));
        internal static HashSet<string> WaitingForWindow = new HashSet<string>();
        private bool ScanningClients;

        [DllImport("user32.dll")] static extern bool SetForegroundWindow(IntPtr h);
        [DllImport("user32.dll")] static extern bool IsIconic(IntPtr h);

        // joining would close these accounts' open clients (Roblox kicks the old session), so ask first
        internal static bool ConfirmMoveRunning(IEnumerable<Account> accounts)
        {
            var open = accounts.Where(a => a != null && IsRunning(a)).Select(a => a.Username).ToList();
            if (open.Count == 0) return true;
            string who = open.Count == 1 ? $"{open[0]} is" : $"{open.Count} of these accounts are";
            return MessageBox.Show($"{who} already in game. Joining moves {(open.Count == 1 ? "it" : "them")} to this server and closes the open Roblox window{(open.Count == 1 ? "" : "s")}.\n\nContinue?", "Already in game", MessageBoxButtons.YesNo, MessageBoxIcon.Question, MessageBoxDefaultButton.Button2) == DialogResult.Yes; // Enter keeps the client
        }

        // bring this account's open Roblox window to the front; false when it has closed since the last scan
        private static Dictionary<string, int> TrackerPids = new Dictionary<string, int>(); // from the last client scan, so Show needs no WMI query on the UI thread
        static bool Front(int pid) { try { var h = System.Diagnostics.Process.GetProcessById(pid).MainWindowHandle; if (h == IntPtr.Zero) return false; if (IsIconic(h)) ShowWindow(h, 9); SetForegroundWindow(h); return true; } catch { return false; } } // 9 = SW_RESTORE
        private static bool ShowClient(Account a)
        {
            if (TrackerPids.TryGetValue(a.BrowserTrackerID ?? "", out int known) && Front(known)) return true;
            using (var q = new System.Management.ManagementObjectSearcher("SELECT ProcessId, CommandLine FROM Win32_Process WHERE Name='RobloxPlayerBeta.exe'"))
            using (var list = q.Get())
                foreach (var o in list)
                {
                    var m = System.Text.RegularExpressions.Regex.Match(o["CommandLine"]?.ToString() ?? "", Account.TrackerPattern);
                    if (!m.Success || m.Groups[1].Value != a.BrowserTrackerID) continue;
                    try
                    {
                        var h = System.Diagnostics.Process.GetProcessById(Convert.ToInt32(o["ProcessId"])).MainWindowHandle;
                        if (h == IntPtr.Zero) continue;
                        if (IsIconic(h)) ShowWindow(h, 9); // SW_RESTORE
                        SetForegroundWindow(h);
                        return true;
                    }
                    catch { }
                }
            return false;
        }

        private async void ScanClients()
        {
            if (ScanningClients) return;
            ScanningClients = true;
            try
            {
                var waiting = new HashSet<string>();
                var set = await Task.Run(() =>
                {
                    HashSet<int> visible = null;
                    try { visible = ClientReaper.Check(); } catch (Exception x) { Program.Logger.Warn("Client cleanup: " + x.Message); } // closed windows never leave a background process
                    var found = new HashSet<string>(); var pids = new Dictionary<string, int>(); var all = new List<KeyValuePair<string, int>>();
                    using (var q = new System.Management.ManagementObjectSearcher("SELECT ProcessId, CommandLine FROM Win32_Process WHERE Name='RobloxPlayerBeta.exe'"))
                    using (var list = q.Get())
                        foreach (var o in list) { var m = System.Text.RegularExpressions.Regex.Match(o["CommandLine"]?.ToString() ?? "", Account.TrackerPattern); if (m.Success) { found.Add(m.Groups[1].Value); pids[m.Groups[1].Value] = Convert.ToInt32(o["ProcessId"]); all.Add(new KeyValuePair<string, int>(m.Groups[1].Value, Convert.ToInt32(o["ProcessId"]))); } }
                    if (visible != null) foreach (var item in pids) if (!visible.Contains(item.Value)) waiting.Add(item.Key);
                    TrackerPids = pids;
                    try { AutoRejoin.Check(all); } catch (Exception x) { Program.Logger.Warn("Auto rejoin: " + x.Message); }
                    return found;
                });
                if (!set.SetEquals(RunningTrackers) || !waiting.SetEquals(WaitingForWindow)) { WaitingForWindow = waiting; RunningTrackers = set; UpdateCounts(); Invalidate(true); }
            }
            catch (Exception x) { Program.Logger.Warn("Client scan: " + x.Message); }
            finally { ScanningClients = false; }
        }

        internal static (Health State, string Note) HealthOf(Account a) => a != null && AccountHealth.TryGetValue(a.UserID, out var h) ? h : (Health.Unknown, "");
        private bool CheckingHealth;

        internal static readonly Dictionary<long, Image> Headshots = new Dictionary<long, Image>();
        private static readonly HttpClient Http = new HttpClient { Timeout = TimeSpan.FromSeconds(20) };
        private static readonly Dictionary<long, string> HeadshotUrls = new Dictionary<long, string>();
        private bool LoadingHeadshots, HeadshotsAgain;

        // plain menu texts; the control server still accepts the designer names
        internal static readonly Dictionary<string, string> MenuRenames = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
                ["Remove Account"] = "Remove account", ["Copy Username"] = "Copy username", ["Copy Password"] = "Copy password",
                ["Copy User Pass Combo"] = "Copy username:password", ["Copy Profile"] = "Copy profile link", ["Copy UserId"] = "Copy user ID",
                ["Sort Alphabetically"] = "Sort A to Z", ["Quick Log In"] = "Quick login…", ["Toggle"] = "Show or hide groups", ["Move Account To"] = "Move to group…",
                ["Copy Group"] = "Copy group name", ["Manual Login"] = "Log in manually", ["User:Pass"] = "From username:password…", ["Cookie(s)"] = "From cookies…",
                ["Custom (URL + JS)"] = "Custom (address + script)", ["URL"] = "Address…", ["URL + Javascript"] = "Address + JavaScript…", ["Join Group"] = "Join a Roblox group…",
        };

        private void BuildShell()
        {
            var menuText = MenuRenames;
            // "Account tools…": password, email, display name, friends, follow privacy
            AccountsStrip.Items.Insert(AccountsStrip.Items.IndexOf(quickLogInToolStripMenuItem) + 1, new ToolStripMenuItem("Account tools…", null, BrowserButton_Click));
            IEnumerable<ToolStripItem> MenuItems(ToolStripItemCollection items) { foreach (ToolStripItem i in items) { yield return i; if (i is ToolStripDropDownItem d) foreach (var j in MenuItems(d.DropDownItems)) yield return j; } }
            foreach (var strip in GetType().GetFields(System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic).Where(f => typeof(ToolStrip).IsAssignableFrom(f.FieldType)).Select(f => f.GetValue(this) as ToolStrip).Where(t => t != null))
                foreach (var item in MenuItems(strip.Items)) if (menuText.TryGetValue(item.Text.Replace("&", ""), out var plain)) item.Text = plain;

            SuspendLayout();

            Icon = Program.AppIcon ?? Icon;
            MinimumSize = new Size(S(1120), S(640));
            if (ClientSize.Width < S(1240)) ClientSize = new Size(S(1240), S(760));
            var wa = Screen.FromPoint(Cursor.Position).WorkingArea; // open centred on the screen the user is on
            MinimumSize = new Size(Math.Min(MinimumSize.Width, wa.Width), Math.Min(MinimumSize.Height, wa.Height));
            Size = new Size(Math.Min(Width, wa.Width), Math.Min(Height, wa.Height)); // never larger than the screen
            StartPosition = FormStartPosition.Manual;
            Location = new Point(wa.Left + Math.Max(0, (wa.Width - Width) / 2), wa.Top + Math.Max(0, (wa.Height - Height) / 2));

            foreach (Control c in new Control[] { CurrentPlace, PlaceID, JobID, Alias, DescriptionBox, UserID, DownloadProgressBar, DLChromiumLabel })
                c.Anchor = AnchorStyles.Top | AnchorStyles.Left; // drop the designer anchors; the new hosts set their own

            var legacy = new Panel { Visible = false, Name = "Legacy" };
            foreach (Control c in Controls.Cast<Control>().ToArray())
                if (c != PasswordPanel) legacy.Controls.Add(c);

            BuildSidebar();
            BuildDetail();
            BuildMain();

            Controls.Add(ShellMain);
            Controls.Add(ShellDetail);
            Controls.Add(ShellSide);
            Controls.Add(legacy);
            PasswordPanel.BringToFront();

            BuildTray();

            // The card's ••• menu holds account actions only.
            foreach (var item in new ToolStripItem[] { addAccountsToolStripMenuItem, infoToolStripMenuItem, ShowDetailsToolStripMenuItem })
                AccountsStrip.Items.Remove(item);

            StatusTimer = new System.Windows.Forms.Timer { Interval = 2000, Enabled = true };
            StatusTimer.Tick += (s, e) => UpdateStatusCard();
            var clientTimer = new System.Windows.Forms.Timer { Interval = 5000, Enabled = true };
            clientTimer.Tick += (s, e) => { ScanClients(); try { RunSchedules(); } catch (Exception x) { Program.Logger.Warn("Schedule: " + x.Message); } };
            ScanClients();
            var saverTimer = new System.Windows.Forms.Timer { Interval = 500, Enabled = true };
            saverTimer.Tick += (s, e) => { try { AltSaver.Tick(); } catch (Exception x) { Program.Logger.Warn("Alt saver: " + x.Message); saverTimer.Interval = 5000; } };
            Application.ApplicationExit += (s, e) => { try { AltSaver.RestoreAll(); } catch { } }; // sound and priority back to normal
            var healthTimer = new System.Windows.Forms.Timer { Interval = 3 * 60 * 1000, Enabled = true }; // also catches a re-login done through Add account
            healthTimer.Tick += (s, e) => CheckAccountHealth();

            ShowSignal = new EventWaitHandle(false, EventResetMode.AutoReset, Program.ShowWindowSignal);
            ThreadPool.RegisterWaitForSingleObject(ShowSignal, (s, t) => this.InvokeIfRequired(ShowFromTray), null, -1, false);

            AccountsView.ItemsChanged += (s, e) => AccountsChanged();
            FormClosed += (s, e) => { if (Tray != null) { Tray.Visible = false; Tray.Dispose(); } };

            ShellBuilt = true;
            StyleShell();
            UpdateStatusCard();
            UpdateCounts();
            UpdateDetail();
            LoadHeadshots();
            CheckAccountHealth();
            ControlServer.Sync();
            RejoinScripts.Start();

            ResumeLayout(true);

            Shown += (s, e) => BeginInvoke(new MethodInvoker(ApplyCardView));
        }

        // Tile size only sticks when the view switches after the list's handle exists.
        internal void ApplyCardView()
        {
            if (!ShellBuilt) return;
            if (AccountsList.Select(a => a.Group ?? "").Distinct().Count() <= 1) AccountsView.ShowGroups = false; // one group: its header is noise
            AccountsView.View = View.Details;
            AccountsView.View = View.Tile;
            FitTiles(true);
        }

        // Stretch the cards so each row fills the list width.
        private bool RebuildQueued; // one list rebuild per burst of resizes

        private void FitTiles(bool force = false)
        {
            if (!ShellBuilt || !AccountsView.IsHandleCreated) return;
            int full = AccountsView.Width - S(4), n = Math.Max(1, AccountsView.GetItemCount());
            int cols = Math.Max(1, full / S(210)), rows = (n + cols - 1) / cols;
            int avail = rows * S(150) > AccountsView.Height ? full - SystemInformation.VerticalScrollBarWidth : full; // keep room for a scrollbar only when one will show
            cols = Math.Max(1, avail / S(210));
            var size = new Size(Math.Max(S(200), avail / cols), S(150));
            if (force || AccountsView.TileSize != size) { AccountsView.TileSize = size; if (!RebuildQueued) { RebuildQueued = true; BeginInvoke((Action)(() => { RebuildQueued = false; AccountsView.BuildList(true); })); } } // tile view keeps its column pitch on resize until the items are re-added
        }

        // ---------- Sidebar ----------
        private void BuildSidebar()
        {
            ShellSide = new Panel { Dock = DockStyle.Left, Width = S(220), Padding = new Padding(S(14), S(18), S(14), S(16)) };

            var nav = new FlowLayoutPanel { Dock = DockStyle.Top, FlowDirection = FlowDirection.TopDown, WrapContents = false, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, Margin = Padding.Empty };

            var brand = new Panel { Size = new Size(S(192), S(56)), Margin = new Padding(0, 0, 0, S(10)) };
            var logo = new PictureBox { Image = Program.LogoImage, SizeMode = PictureBoxSizeMode.Zoom, Size = new Size(S(36), S(36)), Location = new Point(S(4), S(4)), BackColor = Color.Transparent };
            var name = new Label { Text = "Spawnline", Font = FontBrand, AutoSize = true, Location = new Point(S(48), S(2)), Tag = "fg:text" };
            var tag = new Label { Text = "multi Roblox", Font = FontSmall, AutoSize = true, Location = new Point(S(50), S(24)), Tag = "fg:cyan" };
            brand.Controls.AddRange(new Control[] { logo, name, tag });
            nav.Controls.Add(brand);

            void Nav(string icon, string text, Action click, bool active = false)
            {
                var b = new ShellButton { Icon = icon, Text = text, Size = new Size(S(192), S(36)), Margin = new Padding(0, 0, 0, S(4)), Align = ContentAlignment.MiddleLeft, Active = active, Kind = ShellButton.Style.Nav };
                b.Click += (s, e) => click();
                nav.Controls.Add(b);
            }

            Nav("\uE716", "Accounts", () => AccountsView.Focus(), true);
            Nav("\uE81C", "Recent games", () => RGForm.ShowForm());
            Nav("\uE711", "Kill all Roblox", () => { foreach (var p in Process.GetProcessesByName("RobloxPlayerBeta")) try { p.Kill(); } catch { } }); // no question (owner 2026-12-18); Kill exits never auto-rejoin
            var divider = new Panel { Size = new Size(S(192), S(17)), Margin = Padding.Empty };
            divider.Paint += (s, e) => { using (var p = new Pen(Pal.Line)) e.Graphics.DrawLine(p, S(12), S(8), divider.Width - S(12), S(8)); }; // painted: the theme pass resets BackColor
            nav.Controls.Add(divider);
            Nav("\uE713", "Settings", () => ConfigButton_Click(this, EventArgs.Empty));

            var tile = new ShellButton { Icon = "\uE8A9", Text = "Tile Roblox windows", Dock = DockStyle.Bottom, Height = S(36), Kind = ShellButton.Style.Secondary };
            tile.Click += (s, e) => TileMenu().Show(tile, new Point(0, 0), ToolStripDropDownDirection.AboveRight);

            // Auto tile: re-tiles in the chosen mode whenever a Roblox window opens or closes (ini AutoTile, default off; mode = TileSlots, default auto fit)
            var autoTile = new ShellButton { Name = "AutoTileButton", Icon = "\uE8A9", Dock = DockStyle.Bottom, Height = S(36), Kind = ShellButton.Style.Toggle };
            void ShowAutoTile() { autoTile.Active = AutoTileOn; autoTile.Text = "Auto: " + (AutoTileOn ? "ON" : "OFF"); autoTile.Invalidate(); }
            autoTile.Click += (s, e) =>
            {
                var m = AutoTileMenu = new ContextMenuStrip(); // a field, so the control API's menu route finds it
                var off = new ToolStripMenuItem("Off") { Checked = !AutoTileOn };
                off.Click += (s2, e2) => { SetAutoTile(false); ShowAutoTile(); };
                m.Items.Add(off);
                m.Items.Add(new ToolStripSeparator());
                foreach (var (text, n) in new[] { ("Auto fit all open instances", 0), ("Room for 4 instances", 4), ("Room for 10 instances", 10), ("Room for 20 instances", 20) })
                {
                    var it = new ToolStripMenuItem(text) { Checked = AutoTileOn && TileSlots() == n };
                    it.Click += (s2, e2) => { General.Set("TileSlots", n.ToString()); SetAutoTile(true); ShowAutoTile(); };
                    m.Items.Add(it);
                }
                m.Show(autoTile, new Point(0, 0), ToolStripDropDownDirection.AboveRight);
            };
            ShowAutoTile();
            if (AutoTileOn) StartAutoTile();

            // Auto Rejoin master switch: always visible; off stops every rejoin script, on starts the enabled ones (Classes/RejoinScripts.cs)
            var rejoin = new ShellButton { Name = "AutoRejoinButton", Icon = "\uE895", Dock = DockStyle.Bottom, Height = S(36), Kind = ShellButton.Style.Toggle };
            void ShowRejoin() { rejoin.Active = RejoinScripts.On; rejoin.Text = "Auto Rejoin: " + (RejoinScripts.On ? "ON" : "OFF"); rejoin.Invalidate(); }
            rejoin.Click += (s, e) => RejoinScripts.SetMaster(!RejoinScripts.On);
            RejoinScripts.MasterChanged += ShowRejoin;
            ShowRejoin();
            var gap3 = new Panel { Dock = DockStyle.Bottom, Height = S(8) };

            StatusCard = new ShellButton { Dock = DockStyle.Bottom, Height = S(78), Kind = ShellButton.Style.Status };
            StatusCard.Click += (s, e) => StatusCardClicked();

            var gap = new Panel { Dock = DockStyle.Bottom, Height = S(8) };
            var gap2 = new Panel { Dock = DockStyle.Bottom, Height = S(8) };

            DownloadProgressBar.Dock = DockStyle.Bottom; DownloadProgressBar.Height = S(8);
            DLChromiumLabel.Dock = DockStyle.Bottom; DLChromiumLabel.AutoSize = false; DLChromiumLabel.Height = S(20);

            // Dock order: the control added last docks first (lowest in the bottom stack).
            ShellSide.Controls.Add(nav);
            ShellSide.Controls.Add(DLChromiumLabel);
            ShellSide.Controls.Add(DownloadProgressBar);
            ShellSide.Controls.Add(gap2);
            ShellSide.Controls.Add(StatusCard);
            ShellSide.Controls.Add(gap);
            ShellSide.Controls.Add(rejoin);
            ShellSide.Controls.Add(gap3);
            ShellSide.Controls.Add(autoTile);
            ShellSide.Controls.Add(tile);
        }

        // ---------- Main column ----------
        private void BuildMain()
        {
            ShellMain = new Panel { Dock = DockStyle.Fill };

            ShellTop = new Panel { Dock = DockStyle.Top, Height = S(78) };
            TitleLabel = new Label { Text = "Accounts", Font = FontTitle, AutoSize = true, Location = new Point(S(22), S(14)), Tag = "fg:text" };
            CountLabel = new Label { Font = FontBody, AutoSize = true, Location = new Point(S(25), S(46)), Tag = "fg:sub" };

            var searchBox = new RoundBox { Size = new Size(S(240), S(36)), Anchor = AnchorStyles.Top | AnchorStyles.Right };
            SearchBox = new TextBox { Name = "SearchBox", BorderStyle = BorderStyle.None, Font = FontBody, Location = new Point(S(36), S(9)), Width = S(194), Anchor = AnchorStyles.Left | AnchorStyles.Right | AnchorStyles.Top };
            Placeholder(SearchBox, "Search accounts");
            SearchBox.TextChanged += (s, e) => ApplySearch();
            searchBox.Controls.Add(SearchBox);
            searchBox.Controls.Add(new Label { Text = "\uE721", Font = FontIcon, AutoSize = false, Location = new Point(S(10), S(8)), Size = new Size(S(20), S(20)), Tag = "fg:sub" });

            var add = new ShellButton { Icon = "\uE710", Text = "Add account", Size = new Size(S(144), S(36)), Anchor = AnchorStyles.Top | AnchorStyles.Right, Kind = ShellButton.Style.Secondary }; /* Join is the one primary action on screen */
            var browserLogin = new ToolStripMenuItem("Log in with browser");
            browserLogin.Click += (s, e) => { if (Add.Enabled && Add.Visible) Add_Click(Add, EventArgs.Empty); };
            AddAccountsStrip.Items.Insert(0, browserLogin);
            add.Click += (s, e) => AddAccountsStrip.Show(add, new Point(0, add.Height));

            ShellTop.Controls.AddRange(new Control[] { TitleLabel, CountLabel, searchBox, add });
            ShellTop.Layout += (s, e) => // also runs when the count line changes
            {
                int r = ShellTop.Width - S(22);
                add.Location = new Point(r - add.Width, S(18));
                int need = CountLabel.Left + TextRenderer.MeasureText(CountLabel.Text, CountLabel.Font).Width + S(16); // the search box gives way before the count line does
                searchBox.Width = Math.Max(S(160), Math.Min(S(240), add.Left - S(12) - need));
                searchBox.Location = new Point(add.Left - S(12) - searchBox.Width, S(18));
                CountLabel.AutoSize = false; CountLabel.AutoEllipsis = true; // never runs under the search box on narrow windows
                CountLabel.Size = new Size(Math.Max(S(40), searchBox.Left - S(16) - CountLabel.Left), S(20));
            };

            ShellLaunch = new Panel { Dock = DockStyle.Bottom, Height = S(108) };
            ShellLaunch.Paint += (s, e) => { using (var p = new Pen(Pal.Line)) e.Graphics.DrawLine(p, 0, 0, ShellLaunch.Width, 0); };
            CurrentPlace.AutoSize = false; CurrentPlace.AutoEllipsis = true; CurrentPlace.Font = FontBold; CurrentPlace.Location = new Point(S(22), S(12)); CurrentPlace.Size = new Size(S(400), S(22)); CurrentPlace.Tag = "fg:text";

            var placeBox = Field(PlaceID, S(130), "Place ID");
            var history = new ShellButton { Icon = "\uE81C", Text = "", Tip = "Recent games", Size = new Size(S(36), S(36)), Kind = ShellButton.Style.Secondary };
            history.Click += (s, e) => RGForm.ShowForm();
            ShellTips.SetToolTip(history, "Recent games");
            var jobBox = Field(JobID, S(200), "Job ID or link");
            ShuffleToggle = new ShellButton { Icon = "\uE8B1", Text = "Random", Size = new Size(S(108), S(36)), Kind = ShellButton.Style.Toggle, Active = ShuffleJobID };
            ShuffleToggle.Click += (s, e) => { ShuffleIcon_Click(ShuffleIcon, EventArgs.Empty); ShuffleToggle.Active = ShuffleJobID; ShuffleToggle.Invalidate(); };
            ShellTips.SetToolTip(ShuffleToggle, "Join a random server when no Job ID is set");
            JoinButton = new ShellButton { Icon = "\uE768", Text = "Join", Size = new Size(S(124), S(36)), Kind = ShellButton.Style.Primary };
            JoinButton.Click += (s, e) => JoinServer_Click(JoinServer, EventArgs.Empty);
            var save = new ShellButton { Icon = "\uE74E", Text = "Save", Size = new Size(S(92), S(36)), Kind = ShellButton.Style.Ghost };
            ShellTips.SetToolTip(save, "Remember this Place ID and Job ID: on the selected accounts, or as the default when none is selected");
            save.Click += (s, e) => SavePlace(save);

            Label FieldLabel(string t) => new Label { Text = t, Font = FontCaps, AutoSize = true, Tag = "fg:sub" };
            var placeLabel = FieldLabel("PLACE ID"); var jobLabel = FieldLabel("SERVER  ·  OPTIONAL");
            SavedTag = new Label { Font = FontCaps, AutoSize = true, Tag = "fg:purple", Visible = false };
            ShellTips.SetToolTip(SavedTag, "Selecting this account loaded the Place ID and Job ID saved on it (Save button). Join uses them.");
            ShellLaunch.Controls.AddRange(new Control[] { CurrentPlace, placeLabel, jobLabel, placeBox, history, jobBox, ShuffleToggle, save, JoinButton, SavedTag });
            ShellLaunch.Resize += (s, e) =>
            {
                int y = S(60), x = S(22);
                placeLabel.Location = new Point(x + S(2), S(40));
                CurrentPlace.Width = ShellLaunch.Width - S(44) - (SavedTag.Visible ? SavedTag.Width + S(12) : 0);
                SavedTag.Location = new Point(ShellLaunch.Width - S(22) - SavedTag.Width, S(16));
                placeBox.Location = new Point(x, y); x += placeBox.Width + S(6);
                history.Location = new Point(x, y); x += history.Width + S(10);
                bool tight = ShellLaunch.Width < S(640); // narrow window: Random and Save keep only their icons so the Job ID box stays usable
                ShuffleToggle.Text = tight ? "" : "Random"; ShuffleToggle.Width = tight ? S(36) : S(108);
                save.Text = tight ? "" : "Save"; save.Width = tight ? S(36) : S(108); // same width as Random: one button size in the row
                JoinButton.Location = new Point(ShellLaunch.Width - S(22) - JoinButton.Width, y);
                save.Location = new Point(JoinButton.Left - S(8) - save.Width, y);
                ShuffleToggle.Location = new Point(save.Left - S(8) - ShuffleToggle.Width, y);
                jobBox.Location = new Point(x, y);
                jobLabel.Location = new Point(x + S(2), S(40));
                jobBox.Width = Math.Max(S(80), ShuffleToggle.Left - S(10) - x);
            };

            var listHost = new Panel { Dock = DockStyle.Fill, Padding = new Padding(S(15), 0, S(8), S(4)) };
            AccountsView.Parent = listHost;
            AccountsView.Dock = DockStyle.Fill;
            AccountsView.BorderStyle = BorderStyle.None;
            AccountsView.View = View.Tile;
            AccountsView.OwnerDraw = true;
            AccountsView.ItemRenderer = new AccountCardRenderer();
            AccountsView.TileSize = new Size(S(216), S(150));
            AccountsView.Resize += (s, e) => FitTiles();
            AccountsView.HandleCreated += (s, e) => ShellSkin.SetWindowTheme(AccountsView.Handle, "DarkMode_Explorer", null); if (AccountsView.IsHandleCreated) ShellSkin.SetWindowTheme(AccountsView.Handle, "DarkMode_Explorer", null); // dark scrollbar (tile view has no column lines to worry about)
            AccountsView.HeaderStyle = ColumnHeaderStyle.None;
            AccountsView.UseFiltering = true;
            AccountsView.MouseClick += AccountsView_CardClick;
            AccountsView.MouseDoubleClick += (s, e) => { if (e.Button == MouseButtons.Left && AccountsView.GetItemAt(e.X, e.Y) != null) JoinServer_Click(JoinServer, EventArgs.Empty); };
            Rectangle hoverZone = Rectangle.Empty; // the button under the mouse, repainted when it changes
            Rectangle hoverCard = Rectangle.Empty;
            void SetHover(Point pt)
            {
                var it = AccountsView.GetItemAt(pt.X, pt.Y);
                var zone = it == null ? Rectangle.Empty : new[] { AccountCardRenderer.PlayRect(it.Bounds), AccountCardRenderer.MoreRect(it.Bounds) }.FirstOrDefault(z => z.Contains(pt));
                AccountCardRenderer.AccountsHover = pt;
                var card = it == null ? Rectangle.Empty : AccountCardRenderer.MoreRect(it.Bounds); // the ••• of the hovered card lights up
                if (card != hoverCard) { if (!hoverCard.IsEmpty) AccountsView.Invalidate(hoverCard); if (!card.IsEmpty) AccountsView.Invalidate(card); hoverCard = card; }
                if (zone == hoverZone) return;
                if (!hoverZone.IsEmpty) AccountsView.Invalidate(hoverZone);
                if (!zone.IsEmpty) AccountsView.Invalidate(zone);
                hoverZone = zone;
                AccountsView.Cursor = zone.IsEmpty ? Cursors.Default : Cursors.Hand;
            }
            AccountsView.MouseMove += (s, e) => SetHover(e.Location);
            AccountsView.MouseLeave += (s, e) => SetHover(new Point(-1, -1));
            AccountsView.SelectedIndexChanged += (s, e) => { UpdateDetail(); UpdateCounts(); };

            ShellMain.Controls.Add(listHost);
            ShellMain.Controls.Add(ShellLaunch);
            ShellMain.Controls.Add(ShellTop);
        }

        // placeholder in the app's colour (Windows' cue banner is barely visible on dark fields); hides while focused or filled
        static JObject Obj(string json) { try { return JObject.Parse(json); } catch { return null; } } // one odd body must not stop the other accounts' checks

        internal static void Placeholder(TextBox t, string text)
        {
            /* repeat calls only update the text: removing the hint would leave its handlers on the box */
            if (t.Controls.OfType<Label>().Any(l => (l.Tag as string) == "placeholder")) { t.Controls.OfType<Label>().First(l => (l.Tag as string) == "placeholder").Text = text; return; } // already wired: just update the text
            var hint = new Label { Text = text, Tag = "placeholder", AutoSize = false, Dock = DockStyle.Fill, TextAlign = ContentAlignment.MiddleLeft, AutoEllipsis = true, UseMnemonic = false, Cursor = Cursors.IBeam, ForeColor = Color.FromArgb(0x8C, 0x8C, 0xA2) };
            void Sync() { hint.BackColor = t.BackColor; hint.Font = t.Font; hint.Visible = t.TextLength == 0 && !t.Focused; }
            hint.Click += (s, e) => t.Focus();
            t.TextChanged += (s, e) => Sync(); t.GotFocus += (s, e) => Sync(); t.LostFocus += (s, e) => Sync();
            t.BackColorChanged += (s, e) => Sync(); t.FontChanged += (s, e) => Sync();
            t.Controls.Add(hint); Sync();
        }

        private RoundBox Field(TextBox box, int width, string cue)
        {
            var host = new RoundBox { Size = new Size(width, S(36)) };
            box.Parent = host;
            box.BorderStyle = BorderStyle.None;
            box.Font = FontBody;
            box.Location = new Point(S(10), S(9));
            box.Width = width - S(20);
            box.Anchor = AnchorStyles.Left | AnchorStyles.Right | AnchorStyles.Top;
            Placeholder(box, cue);
            return host;
        }

        // ---------- Detail panel ----------
        private void BuildDetail()
        {
            ShellDetail = new Panel { Dock = DockStyle.Right, Width = S(284), Padding = new Padding(S(18), S(15), S(18), S(18)) }; // top: "Overview" sits on the same line as the "Accounts" title
            ShellDetail.Paint += (s, e) => { using (var p = new Pen(Pal.Line)) e.Graphics.DrawLine(p, 0, 0, 0, ShellDetail.Height); };

            int w = S(248);
            DetailFields = new FlowLayoutPanel { Dock = DockStyle.Fill, FlowDirection = FlowDirection.TopDown, WrapContents = false }; // fits the minimum height, so no scrollbars
            var flow = (FlowLayoutPanel)DetailFields;

            DetailAvatar = new AvatarBox { Size = new Size(w, S(92)), Margin = new Padding(0, 0, 0, S(6)) };
            DetailName = new Label { Font = new Font("Segoe UI Semibold", 12f), AutoSize = false, Size = new Size(w, S(26)), TextAlign = ContentAlignment.MiddleCenter, AutoEllipsis = true, Tag = "fg:text" };
            DetailStatus = new Label { Font = FontBody, AutoSize = false, Size = new Size(w, S(38)), TextAlign = ContentAlignment.MiddleCenter, Margin = new Padding(0, 0, 0, S(10)) };
            DetailHint = new Label { Font = FontBody, AutoSize = false, Size = new Size(w, S(222)), Text = "", Tag = "fg:sub" };
            DetailHint.Paint += (s, e) => PaintOverview(e.Graphics, DetailHint.ClientRectangle);
            DetailHint.Cursor = Cursors.Hand;
            DetailHint.MouseMove += (s, e) => { int i = (e.Y - S(8)) / S(40); i = e.Y < S(8) || i > 3 ? -1 : i; if (i != OverviewHover) { OverviewHover = i; DetailHint.Invalidate(); } };
            DetailHint.MouseLeave += (s, e) => { OverviewHover = -1; DetailHint.Invalidate(); };
            DetailHint.MouseClick += (s, e) =>
            {
                int i = (e.Y - S(8)) / S(40);
                if (i < 0 || i > 3) return;
                StatusFilter = i == 0 || StatusFilter == i ? 0 : i; // click again (or "Accounts") to show all
                ApplySearch(); DetailHint.Invalidate();
            };

            Label Caps(string t) => new Label { Text = t, Font = FontCaps, AutoSize = false, Size = new Size(w, S(16)), Margin = new Padding(0, S(8), 0, S(3)), Tag = "fg:sub" };

            var aliasBox = Field(Alias, w, "Alias");
            Alias.KeyDown += (s, e) => { if (e.KeyCode == Keys.Enter) { e.SuppressKeyPress = true; SaveAliasIfChanged(); } };
            Alias.Leave += (s, e) => SaveAliasIfChanged();

            var descHost = new RoundBox { Size = new Size(w, S(84)) };
            DescriptionBox.Parent = descHost; DescriptionBox.BorderStyle = BorderStyle.None; DescriptionBox.Font = FontBody;
            DescriptionBox.Location = new Point(S(10), S(8)); DescriptionBox.Size = new Size(w - S(20), S(68)); DescriptionBox.Anchor = AnchorStyles.Left | AnchorStyles.Right | AnchorStyles.Top | AnchorStyles.Bottom;
            DescriptionBox.Leave += (s, e) => SaveDescriptionIfChanged();
            var descHint = new Label { Text = "Notes about this account", Font = FontBody, ForeColor = Pal.Grey, BackColor = Pal.Panel, AutoSize = true, Location = DescriptionBox.Location, Cursor = Cursors.IBeam };
            descHint.Click += (s, e) => DescriptionBox.Focus();
            void DescHint() => descHint.Visible = DescriptionBox.TextLength == 0 && !DescriptionBox.Focused; // rich text boxes have no placeholder
            DescriptionBox.TextChanged += (s, e) => DescHint(); DescriptionBox.GotFocus += (s, e) => DescHint(); DescriptionBox.LostFocus += (s, e) => DescHint();
            descHost.Controls.Add(descHint); descHint.BringToFront(); DescHint();

            DetailGroup = new Label { Font = FontBody, AutoSize = false, Size = new Size(w - S(80), S(30)), TextAlign = ContentAlignment.MiddleLeft, AutoEllipsis = true, Tag = "fg:text" };
            var groupRow = new Panel { Size = new Size(w, S(30)) };
            var groupChange = new ShellButton { Text = "Change", Kind = ShellButton.Style.Ghost, Tip = "Move to another group", Size = new Size(S(76), S(30)), Location = new Point(w - S(76), 0) };
            groupChange.Click += (s, e) => moveToToolStripMenuItem_Click(groupChange, e);
            groupRow.Controls.Add(DetailGroup); groupRow.Controls.Add(groupChange);
            DetailLastUsed = new Label { Font = FontBody, AutoSize = false, Size = new Size(w, S(20)), Tag = "fg:text" };

            var followRow = new Panel { Size = new Size(w, S(36)) };
            var followBox = Field(UserID, w - S(110), "Friend's username");
            var follow = new ShellButton { Icon = "\uE8FA", Text = "Follow", Size = new Size(S(104), S(36)), Location = new Point(w - S(104), 0), Kind = ShellButton.Style.Secondary };
            follow.Click += (s, e) => Follow_Click(Follow, EventArgs.Empty);
            followRow.Controls.Add(followBox); followRow.Controls.Add(follow);

            ShellButton Quick(string icon, string text, Action click)
            {
                var b = new ShellButton { Icon = icon, Text = text, Size = new Size(w, S(38)), Align = ContentAlignment.MiddleLeft, Kind = ShellButton.Style.Secondary, Margin = new Padding(0, 0, 0, S(8)) };
                b.Click += (s, e) => click();
                OverviewOnly.Add(b);
                return b;
            }
            var quickCaps = Caps("QUICK ACTIONS"); OverviewOnly.Add(quickCaps);
            var quick = new Control[]
            {
                quickCaps,
                Quick("\uE73A", "Select accounts not in game", () => { AccountsView.SelectedObjects = AccountsList.Where(a => HealthOf(a).State != Health.Banned && HealthOf(a).State != Health.NeedsLogin && !IsRunning(a)).ToList(); AccountsView.Focus(); }),
            };
            var recentCaps = Caps("RECENT GAMES"); OverviewOnly.Add(recentCaps);
            var recent = new RecentGamesList { Size = new Size(w, S(4 * 46)), Margin = new Padding(0, 0, 0, 0) };
            recent.Picked += g => { PlaceID.Text = g.Details?.placeId.ToString(); };
            OverviewOnly.Add(recent);
            quick = quick.Concat(new Control[] { recentCaps, recent }).ToArray();

            flow.Controls.AddRange(new Control[] { DetailAvatar, DetailName, DetailStatus, DetailHint });
            flow.Controls.AddRange(quick);
            flow.Controls.AddRange(new Control[] { Caps("ALIAS"), aliasBox, Caps("DESCRIPTION"), descHost, Caps("GROUP"), groupRow, Caps("LAST USED"), DetailLastUsed, Caps("JOIN A FRIEND'S GAME"), followRow });

            var actionsCaps = Caps("ACCOUNT"); actionsCaps.Margin = new Padding(0, S(18), 0, S(3)); flow.Controls.Add(actionsCaps);
            ShellButton Btn(string t, ShellButton.Style k, Action a) { var b = new ShellButton { Text = t, Size = new Size(w, S(36)), Margin = new Padding(0, S(4), 0, S(4)), Kind = k }; b.Click += (s, e) => a(); flow.Controls.Add(b); return b; }

            ShellButton browser = null;
            browser = Btn("Open in browser", ShellButton.Style.Secondary, () => OpenBrowserStrip.Show(browser, new Point(0, browser.Height))); browser.Icon = "\uE774";
            Btn("Remove account", ShellButton.Style.Danger, () => Remove_Click(Remove, EventArgs.Empty)).Margin = new Padding(0, S(16), 0, S(4)); // spaced away from the harmless button above

            foreach (Control c in flow.Controls) c.Margin = new Padding(0, c.Margin.Top, 0, c.Margin.Bottom); // full-width rows, no sideways scrollbar

            ShellDetail.Controls.Add(DetailFields);
            var closeDetail = new ShellButton { Icon = "\uE711", Text = "", Tip = "Back to Overview (Esc)", Kind = ShellButton.Style.Nav, Size = new Size(S(28), S(28)), Anchor = AnchorStyles.Top | AnchorStyles.Right, Location = new Point(ShellDetail.Width - S(36), S(8)) };
            closeDetail.Click += (s, e) => ClearSelection();
            ShellDetail.Controls.Add(closeDetail); closeDetail.BringToFront(); // shown with the other account-only controls in UpdateDetail
        }

        private void SaveAliasIfChanged()
        {
            if (AccountsView.SelectedObjects.Count == 1 && AccountsView.SelectedObject is Account a && (a.Alias ?? "") != Alias.Text)
                SetAlias_Click(SetAlias, EventArgs.Empty);
        }

        private void SaveDescriptionIfChanged()
        {
            if (AccountsView.SelectedObjects.Count == 1 && AccountsView.SelectedObject is Account a && (a.Description ?? "") != DescriptionBox.Text)
                SetDescription_Click(SetDescription, EventArgs.Empty);
        }

        protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
        {
            if (keyData == Keys.Escape && ShellBuilt && AccountsView.SelectedObjects.Count > 0) { ClearSelection(); return true; } // Esc leaves the account panel
            return base.ProcessCmdKey(ref msg, keyData);
        }

        private Label SavedTag;
        private static readonly ToolTip ShellTips = new ToolTip(); // kept in a field so it is not collected

        // tells the user the launch bar shows the account's saved place, not what they typed
        internal void SetSavedTag(string who)
        {
            if (SavedTag == null) return;
            SavedTag.Text = who == null ? "" : $"SAVED PLACE OF {who.ToUpperInvariant()}";
            SavedTag.Visible = who != null;
            SavedTag.Location = new Point(ShellLaunch.Width - S(22) - SavedTag.Width, S(16)); // same spots as the launch bar Resize layout
            CurrentPlace.Width = ShellLaunch.Width - S(44) - (SavedTag.Visible ? SavedTag.Width + S(12) : 0);
        }

        private void ClearSelection()
        {
            AccountsView.SelectedObjects = new List<object>();
            AccountsView_SelectedIndexChanged(AccountsView, EventArgs.Empty);
        }

        private void UpdateDetail()
        {
            if (!ShellBuilt) return;

            int n = AccountsView.SelectedObjects.Count;
            var acc = n == 1 ? AccountsView.SelectedObject as Account : null;
            bool show = n > 0;

            foreach (Control c in DetailFields.Controls) if (c != DetailHint && c != DetailName && c != DetailStatus) c.Visible = show == !OverviewOnly.Contains(c);
            DetailName.TextAlign = show ? ContentAlignment.MiddleCenter : ContentAlignment.MiddleLeft;
            DetailStatus.Visible = show;
            DetailAvatar.Visible = acc != null;
            foreach (Control c in ShellDetail.Controls) if (c != DetailFields) c.Visible = show;
            DetailHint.Visible = !show; // overview when nothing is selected; the panel stays so the grid never reflows
            DetailHint.Invalidate();
            DetailAvatar.Account = acc;
            DetailAvatar.Invalidate();

            if (acc != null)
            {
                DetailName.Text = acc.Username;
                var (text, color) = AccountCardRenderer.StatusOf(acc);
                var health = HealthOf(acc);
                if (health.State != Health.Ok && health.State != Health.Unknown) { text = "⚠ " + health.Note; color = health.State == Health.Banned ? Pal.Red : Pal.Amber; }
                DetailStatus.Text = text; DetailStatus.ForeColor = color;
                DetailGroup.Text = string.IsNullOrEmpty(acc.Group) ? "Default" : acc.Group;
                DetailLastUsed.Text = acc.LastUse == default ? "Never" : $"{AccountCardRenderer.Ago(acc.LastUse)} · {acc.LastUse:MMM d, h:mm tt}";
            }
            else
            {
                DetailName.Text = n > 1 ? $"{n} accounts selected" : "Overview";
                DetailStatus.Text = n > 1 ? "Alias and description apply to all" : "";
                DetailStatus.ForeColor = Pal.Sub;
                DetailGroup.Text = DetailLastUsed.Text = n > 1 ? "—" : "";
            }
        }

        // ---------- Control API (Classes/ControlServer.cs) ----------
        internal object ControlState() => new
        {
            status = StatusCard.Text, statusDetail = StatusCard.SubText,
            game = CurrentPlace.Text, placeId = PlaceID.Text, jobId = JobID.Text, random = ShuffleJobID,
            selected = AccountsView.SelectedObjects.Cast<Account>().Select(a => a.Username).ToList(),
            search = SearchBox.Text, robloxWindows = Process.GetProcessesByName("RobloxPlayerBeta").Length,
        };

        internal object ControlAccounts() => AccountsList.Select(a => new
        {
            username = a.Username, userId = a.UserID, alias = a.Alias, group = a.Group,
            status = AccountCardRenderer.StatusOf(a).Item1, health = HealthOf(a).State.ToString(), healthNote = HealthOf(a).Note,
            selected = AccountsView.SelectedObjects.Contains(a), lastUsed = a.LastUse,
        }).ToList();

        // Script API "launch": same saved-account launch path as Join, one script launch after the other.
        // The place/link the script gives wins over each account's saved place.
        Task ScriptLaunches = Task.CompletedTask;
        internal object ControlLaunch(List<string> names, long place, string job, bool saved = false)
        {
            var pick = names.Select(n => AccountsList.FirstOrDefault(a => string.Equals(a.Username, n, StringComparison.OrdinalIgnoreCase))).Where(a => a != null).Distinct().ToList();
            var missing = names.Where(n => !pick.Any(a => string.Equals(n, a.Username, StringComparison.OrdinalIgnoreCase))).ToList();
            if (pick.Count == 0) throw new Exception("no saved account named " + string.Join(", ", names));
            var noPlace = new List<string>();
            if (saved)
            {
                // Join button: saved place/JobID win, the main window's Place ID is the fallback
                if (place <= 0 && job.Length == 0) long.TryParse(System.Text.RegularExpressions.Regex.Replace(PlaceID.Text, "[^0-9]", ""), out place);
                bool HasSaved(Account a) => long.TryParse(a.GetField("SavedPlaceId"), out long p) && p > 0;
                bool share = job.IndexOf("roblox.com/share?", StringComparison.OrdinalIgnoreCase) >= 0;
                noPlace = pick.Where(a => !HasSaved(a) && place <= 0 && !share).Select(a => a.Username).ToList();
                pick = pick.Where(a => !noPlace.Contains(a.Username)).ToList();
                if (pick.Count == 0) throw new Exception("no saved place for " + string.Join(", ", noPlace) + ", and no Place ID in the main window");
            }
            Program.Logger.Info($"Script launch: {string.Join(", ", pick.Select(a => a.Username))} to {(saved ? "saved place (fallback " + place + ")" : "place " + place)}{(job.Length > 0 ? " (server or link given)" : "")}");
            ScriptLaunches = ScriptLaunches.ContinueWith(async _ =>
            {
                try { LauncherToken = new CancellationTokenSource(); await LaunchAccounts(pick, place, job, UseSaved: saved); }
                catch (Exception x) { Program.Logger.Error("Script launch: " + x.Message); }
            }, TaskScheduler.Default).Unwrap();
            return new { launching = pick.Select(a => a.Username).ToList(), missing, noPlace, place, job, saved };
        }

        internal void ShowToast(string text) { try { Tray?.ShowBalloonTip(4000, "Spawnline script", text, ToolTipIcon.Info); } catch { } }

        internal object ControlMove(string name, int position) // MCP: same result as dragging the card (position counts from 1)
        {
            var a = AccountsList.FirstOrDefault(x => string.Equals(x.Username, name, StringComparison.OrdinalIgnoreCase)) ?? throw new Exception($"no account '{name}'");
            AccountsList.Remove(a);
            AccountsList.Insert(Math.Max(0, Math.Min(AccountsList.Count, position - 1)), a);
            RefreshView(a); SaveAccounts();
            return new { moved = a.Username, order = AccountsList.Select(x => x.Username).ToList() };
        }

        internal object ControlSelect(List<string> names)
        {
            var pick = AccountsList.Where(a => names.Any(n => string.Equals(n, a.Username, StringComparison.OrdinalIgnoreCase))).ToList();
            var missing = names.Where(n => !pick.Any(a => string.Equals(n, a.Username, StringComparison.OrdinalIgnoreCase))).ToList();
            AccountsView.SelectedObjects = pick;
            if (pick.Count > 0) AccountsView.EnsureModelVisible(pick[0]);
            return new { selected = pick.Select(a => a.Username).ToList(), missing };
        }

        // Save: selected accounts keep this place/job; with none selected it becomes the startup default.
        private async void SavePlace(ShellButton button)
        {
            int n = AccountsView.SelectedObjects.Count;
            if (n > 0) SaveToAccount_Click(SaveToAccount, EventArgs.Empty);
            else { General.Set("SavedPlaceId", PlaceID.Text); General.Set("SavedJobId", JobID.Text); }
            button.Text = n > 0 ? $"Saved ({n})" : "Saved"; button.Icon = "\uE73E"; button.Invalidate();
            await Task.Delay(1600);
            button.Text = "Save"; button.Icon = "\uE74E"; button.Invalidate();
        }

        // Empty-state panel: account totals with their colours, then how to select.
        private readonly HashSet<Control> OverviewOnly = new HashSet<Control>();

        private int StatusFilter; // 0 all, 1 in game, 2 need login, 3 banned (Overview rows)

        private int OverviewHover = -1;

        private void PaintOverview(Graphics g, Rectangle r)
        {
            if (AccountsList == null) return;
            int inGame = AccountsList.Count(IsPlaying);
            int login = AccountsList.Count(a => HealthOf(a).State == Health.NeedsLogin), banned = AccountsList.Count(a => HealthOf(a).State == Health.Banned);
            var rows = new (string, int, Color)[] { ("Accounts", AccountsList.Count, Pal.PurpleHi), ("In game", inGame, Pal.Green), ("Logged out", login, Pal.Amber), ("Banned", banned, Pal.Red) };
            g.SmoothingMode = SmoothingMode.AntiAlias;
            int y = S(8), h = S(40), index = 0;
            foreach (var (label, value, color) in rows)
            {
                var row = new Rectangle(0, y, r.Width - 1, h - S(6));
                if (index == OverviewHover && index != StatusFilter && DetailHint.ClientRectangle.Contains(DetailHint.PointToClient(Cursor.Position))) /* only while the mouse is really there: a missed MouseLeave left a row lit */ using (var path = RoundRect(new Rectangle(-S(6), y, r.Width + S(5), h - S(6)), S(8))) using (var b = new SolidBrush(Pal.CardHover)) g.FillPath(b, path); // rows filter the grid: show they are clickable
                if (index++ == StatusFilter && StatusFilter > 0) using (var path = RoundRect(new Rectangle(-S(6), y, r.Width + S(5), h - S(6)), S(8))) using (var b = new SolidBrush(Color.FromArgb(40, color))) g.FillPath(b, path);
                using (var p = new Pen(Pal.Line)) g.DrawLine(p, 0, y + h - S(3), r.Width, y + h - S(3));
                using (var b = new SolidBrush(value > 0 ? color : Pal.Grey)) g.FillEllipse(b, S(2), y + (row.Height - S(8)) / 2, S(8), S(8));
                TextRenderer.DrawText(g, label, FontBody, new Rectangle(S(18), y, row.Width, row.Height), Color.FromArgb(0xC6, 0xC6, 0xD6), TextFormatFlags.VerticalCenter);
                TextRenderer.DrawText(g, value.ToString(), FontBold, new Rectangle(0, y, row.Width - S(2), row.Height), Pal.Text, TextFormatFlags.VerticalCenter | TextFormatFlags.Right);
                y += h;
            }
            TextRenderer.DrawText(g, StatusFilter > 0 ? "Showing only these accounts. Click the row again to show all." : "Click a row to filter. Click a card to edit it; Ctrl+click picks several.", FontSmall, new Rectangle(0, y + S(12), r.Width, S(40)), Pal.Sub, TextFormatFlags.WordBreak);
        }

        private int KnownAccounts = -1;
        private void AccountsChanged()
        {
            if (!ShellBuilt) return;
            UpdateCounts(); DetailHint?.Invalidate(); LoadHeadshots(); FitTiles(); // headshots only fetch the missing ones
            if (AccountsList.Count != KnownAccounts) { KnownAccounts = AccountsList.Count; CheckAccountHealth(); } // network check only when accounts were added or removed
        }

        private void UpdateCounts()
        {
            if (!ShellBuilt || AccountsList == null) return;

            int inGame = AccountsList.Count(IsPlaying);
            int banned = AccountsList.Count(a => HealthOf(a).State == Health.Banned), login = AccountsList.Count(a => HealthOf(a).State == Health.NeedsLogin);
            CountLabel.Text = $"{AccountsList.Count} account{(AccountsList.Count == 1 ? "" : "s")}" + (inGame > 0 ? $" · {inGame} in game" : "") + (login > 0 ? $" · {login} logged out" : "") + (banned > 0 ? $" · {banned} banned" : "");
            ShellTop?.PerformLayout();
            int sel = AccountsView.SelectedObjects.Count;
            JoinButton.Text = sel > 1 ? $"Join ({sel})" : "Join";
        }

        private void ApplySearch()
        {
            string q = SearchBox.Text.Trim();

            AccountsView.ModelFilter = q.Length == 0 && StatusFilter == 0 ? null : new ModelFilter(o => o is Account a && MatchesStatus(a) &&
                (q.Length == 0 || (a.Username ?? "").IndexOf(q, StringComparison.OrdinalIgnoreCase) >= 0 || (a.Alias ?? "").IndexOf(q, StringComparison.OrdinalIgnoreCase) >= 0 ||
                 (a.Description ?? "").IndexOf(q, StringComparison.OrdinalIgnoreCase) >= 0 || (a.Group ?? "").IndexOf(q, StringComparison.OrdinalIgnoreCase) >= 0));
            FitTiles(); // fewer or more cards may add or drop the scrollbar
        }

        private bool MatchesStatus(Account a)
        {
            switch (StatusFilter)
            {
                case 1: return IsPlaying(a);
                case 2: return HealthOf(a).State == Health.NeedsLogin;
                case 3: return HealthOf(a).State == Health.Banned;
                default: return true;
            }
        }

        // strip update tags like "[EP 82]" from game names: they are noise in the launch bar
        internal static string CleanGameTitle(string name)
        {
            // [..] and 【..】 tags anywhere, plus leading (..) tags; the full name stays in the tooltip
            string t = System.Text.RegularExpressions.Regex.Replace(name ?? "", @"\s*(\[[^\]]*\]|【[^】]*】)\s*", " ");
            t = System.Text.RegularExpressions.Regex.Replace(t, @"^(\s*\([^\)]*\))+", "");
            t = System.Text.RegularExpressions.Regex.Replace(t, @"\s{2,}", " ").Trim();
            return t.Length == 0 ? name : t;
        }

        private void AccountsView_CardClick(object sender, MouseEventArgs e)
        {
            if (e.Button != MouseButtons.Left || !(AccountsView.GetItemAt(e.X, e.Y) is OLVListItem item)) return;

            if (AccountCardRenderer.PlayRect(item.Bounds).Contains(e.Location))
            {
                var health = HealthOf(item.RowObject as Account);
                if (health.State == Health.NeedsLogin) { Add_Click(Add, EventArgs.Empty); return; } // logging in again updates this account's cookie
                if (health.State != Health.Banned && IsRunning(item.RowObject as Account))
                {
                    ShowClient((Account)item.RowObject); /* no window found: keep the card running and let the 5 s scan decide; showing Play here would kick the client */
                    return;
                }
                if (health.State == Health.Banned && MessageBox.Show($"{((Account)item.RowObject).Username}: {health.Note}\n\nLaunching it will most likely fail. Try anyway?", "Spawnline", MessageBoxButtons.YesNo, MessageBoxIcon.Warning) != DialogResult.Yes) return;

                AccountsView.SelectedObject = item.RowObject;
                AccountsView_SelectedIndexChanged(AccountsView, EventArgs.Empty);
                JoinServer_Click(JoinServer, EventArgs.Empty);
            }
            else if (AccountCardRenderer.MoreRect(item.Bounds).Contains(e.Location))
            {
                if (!item.Selected) AccountsView.SelectedObject = item.RowObject;
                AccountsStrip.Show(AccountsView, e.Location);
            }
        }

        // ---------- Theme ----------
        private void StyleShell()
        {
            if (!ShellBuilt) return;

            BackColor = Pal.Bg;
            ShellSide.BackColor = ShellDetail.BackColor = ShellLaunch.BackColor = Pal.Side;
            ShellMain.BackColor = ShellTop.BackColor = Pal.Bg;
            AccountsView.Parent.BackColor = AccountsView.BackColor = Pal.Bg;
            AccountsView.ForeColor = Pal.Text;
            AccountsView.HeaderStyle = ColumnHeaderStyle.None;
            AccountsView.CellEditActivation = ObjectListView.CellEditActivateMode.None;

            void Walk(Control parent)
            {
                foreach (Control c in parent.Controls)
                {
                    if (c is ShellButton) { c.Invalidate(); continue; }
                    if (c is RoundBox) c.BackColor = Pal.Panel;
                    else if (c is TextBoxBase) { c.BackColor = Pal.Panel; c.ForeColor = Pal.Text; }
                    else if (c is Label l)
                    {
                        l.BackColor = Color.Transparent;
                        string t = l.Tag as string;
                        if (t == "fg:text") l.ForeColor = Pal.Text; else if (t == "fg:cyan") l.ForeColor = Pal.Cyan; else if (t == "fg:purple") l.ForeColor = Pal.PurpleHi; else if (t == "fg:sub" || t == null) l.ForeColor = Pal.Sub;
                    }
                    else if (c is Panel && !(c is RoundBox) && c.Name != "Legacy" && c != ShellSide && c != ShellDetail && c != ShellLaunch && c != ShellMain && c != ShellTop && c != AccountsView.Parent)
                        c.BackColor = Color.Transparent;

                    if (c.HasChildren && c.Name != "Legacy") Walk(c);
                }
            }

            Walk(ShellSide); Walk(ShellMain); Walk(ShellDetail);
            DetailStatus.ForeColor = DetailStatus.ForeColor == Color.Empty ? Pal.Sub : DetailStatus.ForeColor;
            AccountsView.Invalidate();
        }

        // ---------- Multi Roblox status ----------
        private void UpdateStatusCard()
        {
            if (!ShellBuilt) return;

            bool enabled = General.Get<bool>("EnableMultiRbx");
            if (enabled && rbxMultiMutexes == null) UpdateMultiRoblox(); // keeps retrying until the Roblox that held the lock is closed

            var state = !enabled ? MultiState.Off : rbxMultiMutexes != null ? MultiState.Working : MultiState.CloseRoblox;
            if (TrayMulti != null) TrayMulti.Checked = enabled;
            if (state == CurrentMultiState && StatusCard.Text.Length > 0) return;

            CurrentMultiState = state;
            switch (state)
            {
                case MultiState.Working:
                    StatusCard.Text = "Multi Roblox on"; StatusCard.SubText = "No limit on open accounts."; StatusCard.Accent = Pal.Green; break;
                case MultiState.CloseRoblox:
                    StatusCard.Text = "Close Roblox once"; StatusCard.SubText = "Roblox was open before Spawnline. Close it once, then it works. Click to close it."; StatusCard.Accent = Pal.Amber; break;
                default:
                    StatusCard.Text = "Multi Roblox off"; StatusCard.SubText = "A new client closes the old one. Click to turn on."; StatusCard.Accent = Pal.Grey; break;
            }

            StatusCard.Invalidate();
            if (Tray != null) Tray.Text = "Spawnline - " + StatusCard.Text;
        }

        private void SetMultiRoblox(bool on)
        {
            General.Set("EnableMultiRbx", on ? "true" : "false");
            IniSettings.Save("SpawnlineSettings.ini");
            UpdateMultiRoblox();
            UpdateStatusCard();
        }

        private void StatusCardClicked()
        {
            if (CurrentMultiState == MultiState.Off) { SetMultiRoblox(true); return; }
            if (CurrentMultiState == MultiState.Working) return;

            var players = Process.GetProcessesByName("RobloxPlayerBeta");
            if (players.Length == 0) { UpdateStatusCard(); return; }

            if (MessageBox.Show($"{players.Length} Roblox window(s) are open and hold the Roblox lock.\n\nClose them now so Multi Roblox can start?\n(Anyone in a game there will leave it.)", "Spawnline", MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes) return;

            foreach (var p in players) try { p.Kill(); } catch { }
            Task.Delay(1500).ContinueWith(_ => this.InvokeIfRequired(UpdateStatusCard));
        }

        // ---------- Tile ----------
        [DllImport("user32.dll")] private static extern bool SetWindowPos(IntPtr hWnd, IntPtr after, int x, int y, int cx, int cy, uint flags);
        [DllImport("user32.dll")] private static extern bool ShowWindow(IntPtr hWnd, int cmd);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern IntPtr SendMessage(IntPtr hWnd, int msg, IntPtr wParam, string lParam);

        // Roblox refuses windows smaller than about 1020x797 (at 125 %), so tiles are sized below that minimum,
        // down to a 360x270 floor (SWP_NOSENDCHANGING skips the size check); windows still off screen get pulled back in.
        // "TileOffscreen" setting: plain grid at Roblox's minimum size, windows may go off screen.
        // "Fit all" or a fixed tile size: room for 2..20 windows on the screen; the choice is kept (TileSlots, 0 = fit all)
        ContextMenuStrip TileMenu()
        {
            int saved = TileSlots();
            var m = new ContextMenuStrip();
            void Add(string text, int n) { var it = new ToolStripMenuItem(text) { Checked = n == saved }; it.Click += (s, e) => { General.Set("TileSlots", n.ToString()); TileRobloxWindows(false, n); }; m.Items.Add(it); }
            Add("Auto fit all open instances", 0);
            m.Items.Add(new ToolStripSeparator());
            foreach (int n in new[] { 4, 10, 20 }) Add($"Room for {n} instances", n);
            return m;
        }

        bool AutoTileOn => General.Exists("AutoTile") && General.Get<bool>("AutoTile");
        System.Windows.Forms.Timer AutoTileTimer;
        ContextMenuStrip AutoTileMenu;
        string AutoTileSeen = "";

        void SetAutoTile(bool on)
        {
            General.Set("AutoTile", on ? "true" : "false");
            try { IniSettings.Save("SpawnlineSettings.ini"); } catch { }
            Program.Logger.Info($"Auto tile {(on ? "on, " + (TileSlots() == 0 ? "fit all" : $"room for {TileSlots()}") : "off")}");
            if (on) { AutoTileSeen = ""; StartAutoTile(); } else { AutoTileTimer?.Stop(); AutoTileTimer?.Dispose(); AutoTileTimer = null; }
        }

        // every 1.5 s: when the set of Roblox windows changed and stayed the same for one more check (window fully up), tile them
        void StartAutoTile()
        {
            if (AutoTileTimer != null) return;
            string pending = null;
            AutoTileTimer = new System.Windows.Forms.Timer { Interval = 1500 };
            AutoTileTimer.Tick += (s, e) =>
            {
                string now;
                try { now = string.Join(",", Process.GetProcessesByName("RobloxPlayerBeta").Select(p => { using (p) return p.MainWindowHandle; }).Where(h => h != IntPtr.Zero).Select(h => h.ToInt64()).OrderBy(h => h)); }
                catch { return; }
                if (now == AutoTileSeen) { pending = null; return; }
                if (now != pending) { pending = now; return; }
                AutoTileSeen = now; pending = null;
                if (now.Length > 0) TileRobloxWindows(true);
            };
            AutoTileTimer.Start();
        }

        int TileSlots() { int n = General.Exists("TileSlots") ? General.Get<int>("TileSlots") : 0; return n == 4 || n == 10 || n == 20 ? n : 0; } // older sizes fall back to auto

        // columns x rows for n windows: tiles closest to Roblox's wide shape, few empty cells
        static (int Cols, int Rows) TileGrid(int n, Rectangle area)
        {
            var best = (Cols: n, Rows: 1); double bestScore = double.MaxValue;
            for (int rows = 1; rows <= n; rows++)
            {
                int cols = (int)Math.Ceiling(n / (double)rows);
                double aspect = (area.Width / (double)cols) / (area.Height / (double)rows);
                double score = Math.Abs(Math.Log(aspect / 1.6)) + 0.15 * (cols * rows - n);
                if (score < bestScore) { bestScore = score; best = (cols, rows); }
            }
            return best;
        }

        [DllImport("dwmapi.dll")] static extern int DwmGetWindowAttribute(IntPtr h, int attr, out WinRect r, int size);
        // Windows 10/11 windows have invisible resize borders; the window rect minus the visible frame
        static Padding InvisibleBorder(IntPtr h) =>
            GetWindowRect(h, out var w) && DwmGetWindowAttribute(h, 9, out var f, Marshal.SizeOf<WinRect>()) == 0 // DWMWA_EXTENDED_FRAME_BOUNDS
                ? new Padding(f.Left - w.Left, f.Top - w.Top, w.Right - f.Right, w.Bottom - f.Bottom) : Padding.Empty;

        internal int TileRobloxWindows(bool quiet = false, int slots = -1)
        {
            var windows = Process.GetProcessesByName("RobloxPlayerBeta").Select(p => p.MainWindowHandle).Where(h => h != IntPtr.Zero).ToList();
            if (slots < 0) slots = TileSlots();

            if (windows.Count == 0) { if (!quiet) MessageBox.Show("No Roblox windows are open.", "Spawnline", MessageBoxButtons.OK, MessageBoxIcon.Information); return 0; }

            Rectangle area = Screen.FromControl(this).WorkingArea;
            bool offscreen = General.Exists("TileOffscreen") && General.Get<bool>("TileOffscreen");
            int n = slots > 0 ? slots : windows.Count; // more windows than slots: the extra ones share slots from the start
            var (cols, rows) = TileGrid(n, area);
            int cw = area.Width / cols, ch = area.Height / rows;
            int w = offscreen ? cw : Math.Max(cw, S(360)), h = offscreen ? ch : Math.Max(ch, S(270)); // floor: still playable

            for (int i = 0; i < windows.Count; i++)
            {
                int col = i % n % cols, row = i % n / cols;
                int x = offscreen || cols == 1 ? area.X + col * cw : area.X + col * (area.Width - w) / (cols - 1); // spread so the last column ends at the edge
                int y = offscreen || rows == 1 ? area.Y + row * ch : area.Y + row * (area.Height - h) / (rows - 1);
                ShowWindow(windows[i], 9); // SW_RESTORE
                var b = InvisibleBorder(windows[i]); // grow by it so neighbouring tiles touch with no gap
                SetWindowPos(windows[i], IntPtr.Zero, x - b.Left, y - b.Top, w + b.Horizontal, h + b.Vertical, 0x0004 | 0x0010 | (offscreen ? 0u : 0x0400u)); // NOZORDER | NOACTIVATE | NOSENDCHANGING
                if (offscreen || !GetWindowRect(windows[i], out var r)) continue;
                r.Left += b.Left; r.Top += b.Top; r.Right -= b.Right; r.Bottom -= b.Bottom; // keep the visible frame on screen
                int nx = Math.Max(area.Left, Math.Min(r.Left, area.Right - (r.Right - r.Left))), ny = Math.Max(area.Top, Math.Min(r.Top, area.Bottom - (r.Bottom - r.Top)));
                if (nx != r.Left || ny != r.Top) SetWindowPos(windows[i], IntPtr.Zero, nx - b.Left, ny - b.Top, 0, 0, 0x0001 | 0x0004 | 0x0010); // NOSIZE: Roblox kept a bigger size, keep it on screen
                if (GetWindowRect(windows[i], out var t)) Tiled[windows[i]] = new TileSlot { R = Rectangle.FromLTRB(t.Left, t.Top, t.Right, t.Bottom) };
            }
            if (!offscreen && TileKeeper == null) { TileKeeper = new System.Windows.Forms.Timer { Interval = 400 }; TileKeeper.Tick += (s, e) => KeepTiles(); TileKeeper.Start(); }
            return windows.Count;
        }

        // Roblox puts its own minimum size back when a window comes back from maximized or minimized.
        // Remember each tiled window and put its tile back on that restore; a window the user drags or resizes keeps its new rect.
        class TileSlot { public Rectangle R; public bool Away; }
        readonly Dictionary<IntPtr, TileSlot> Tiled = new Dictionary<IntPtr, TileSlot>();
        System.Windows.Forms.Timer TileKeeper;
        [DllImport("user32.dll")] static extern bool IsZoomed(IntPtr h);
        [DllImport("user32.dll")] static extern bool IsWindow(IntPtr h);

        void KeepTiles()
        {
            foreach (var kv in Tiled.ToList())
            {
                IntPtr h = kv.Key; var slot = kv.Value;
                if (!IsWindow(h)) { Tiled.Remove(h); continue; }
                if (IsZoomed(h) || IsIconic(h)) { slot.Away = true; continue; }
                if (!GetWindowRect(h, out var r)) continue;
                var now = Rectangle.FromLTRB(r.Left, r.Top, r.Right, r.Bottom);
                if (slot.Away) { slot.Away = false; if (now != slot.R) SetWindowPos(h, IntPtr.Zero, slot.R.X, slot.R.Y, slot.R.Width, slot.R.Height, 0x0004 | 0x0010 | 0x0400); }
                else slot.R = now; // user moved or resized it: that is the new tile
            }
            if (Tiled.Count == 0) { TileKeeper.Stop(); TileKeeper.Dispose(); TileKeeper = null; }
        }

        [StructLayout(LayoutKind.Sequential)] private struct WinRect { public int Left, Top, Right, Bottom; }
        [DllImport("user32.dll")] private static extern bool GetWindowRect(IntPtr hWnd, out WinRect r);

        Account Named(string name) => AccountsList.FirstOrDefault(x => string.Equals(x.Username, name, StringComparison.OrdinalIgnoreCase)) ?? throw new Exception($"no account '{name}'");
        internal IntPtr ClientWindow(string name)
        {
            var a = Named(name);
            if (!TrackerPids.TryGetValue(a.BrowserTrackerID ?? "", out int pid)) throw new Exception($"{a.Username} has no open Roblox window");
            var h = Process.GetProcessById(pid).MainWindowHandle;
            return h != IntPtr.Zero ? h : throw new Exception($"{a.Username} has no open Roblox window");
        }
        internal object ControlShowClient(string name) { var a = Named(name); if (!ShowClient(a)) throw new Exception($"{a.Username} has no open Roblox window"); return new { shown = a.Username }; }

        // ---------- Schedules (Settings > Schedule) ----------
        // "ScheduleTime" HH:mm + "ScheduleGroup": once a day, launch that group's accounts that have no client open
        // (each into its saved game, else the default saved game). "CloseAfterHours" > 0: close clients Spawnline launched once they are that old.
        DateTime LastScheduledLaunch = DateTime.MinValue;

        void RunSchedules()
        {
            string at = General.Exists("ScheduleTime") ? General.Get<string>("ScheduleTime").Trim() : "";
            string group = General.Exists("ScheduleGroup") ? General.Get<string>("ScheduleGroup").Trim() : "";
            if (TimeSpan.TryParseExact(at, new[] { @"h\:mm", @"hh\:mm" }, null, out var when) && group.Length > 0 && LastScheduledLaunch.Date != DateTime.Today)
            {
                var now = DateTime.Now.TimeOfDay;
                if (now >= when && now < when.Add(TimeSpan.FromMinutes(30)) && (LauncherToken == null || LauncherToken.IsCancellationRequested)) // a launch already running: try again next scan
                {
                    LastScheduledLaunch = DateTime.Now;
                    var accounts = AccountsList.Where(a => string.Equals(a.Group, group, StringComparison.OrdinalIgnoreCase) && !TrackerPids.ContainsKey(a.BrowserTrackerID ?? "")).ToList();
                    long.TryParse(General.Exists("SavedPlaceId") ? General.Get<string>("SavedPlaceId") : "", out long place);
                    string skip = accounts.Count == 0 ? $"no account of group '{group}' without an open client" : place <= 0 && accounts.Any(a => string.IsNullOrEmpty(a.GetField("SavedPlaceId"))) ? "no default game saved (Save with no account selected)" : null;
                    if (skip != null) { Program.Logger.Warn("Schedule skipped: " + skip); Alerts.Send("Schedule skipped: " + skip + "."); }
                    else
                    {
                        Program.Logger.Info($"Schedule: launching {accounts.Count} accounts of group '{group}'.");
                        LauncherToken = new CancellationTokenSource();
                        new Thread(async () => await LaunchAccounts(accounts, place, "")).Start();
                        Alerts.Send($"Schedule: launching {accounts.Count} accounts of group '{group}'.");
                    }
                }
            }

            int hours = General.Exists("CloseAfterHours") ? General.Get<int>("CloseAfterHours") : 0;
            if (hours <= 0) return;
            foreach (var t in TrackerPids.ToList())
                try
                {
                    using (var p = Process.GetProcessById(t.Value))
                    {
                    if (!p.ProcessName.Equals("RobloxPlayerBeta", StringComparison.OrdinalIgnoreCase) || (DateTime.Now - p.StartTime).TotalHours < hours) continue;
                    string who = AccountsList.FirstOrDefault(a => a.BrowserTrackerID == t.Key)?.Username ?? "a client";
                    p.Kill();
                    Program.Logger.Info($"Schedule: closed {who} after {hours} h.");
                    Alerts.Send($"Schedule: closed {who} after {hours} h.");
                    }
                }
                catch { }
        }

        // ---------- Tray ----------
        private void BuildTray()
        {
            var menu = new ContextMenuStrip();
            menu.Items.Add("Open Spawnline", null, (s, e) => ShowFromTray());
            var tileItem = new ToolStripMenuItem("Tile Roblox windows");
            tileItem.DropDownOpening += (s, e) => { tileItem.DropDownItems.Clear(); tileItem.DropDownItems.AddRange(TileMenu().Items.Cast<ToolStripItem>().ToArray()); };
            tileItem.DropDownItems.Add("..."); // so the arrow shows
            menu.Items.Add(tileItem);
            var report = menu.Items.Add("Roblox process report");
            report.Click += async (s, e) =>
            {
                report.Enabled = false;
                report.Text = "Measuring Roblox...";
                try
                {
                    string summary = await Task.Run(BuildProcessReport);
                    if (IsDisposed) return;
                    using (var dialog = new Form { Text = "Roblox process report", StartPosition = FormStartPosition.CenterScreen,
                        ClientSize = new Size(S(610), S(420)), BackColor = Pal.Bg, MinimizeBox = false })
                    {
                        dialog.Controls.Add(new TextBox { ReadOnly = true, Multiline = true, ScrollBars = ScrollBars.Both,
                            WordWrap = false, Dock = DockStyle.Fill, BackColor = Pal.Bg, ForeColor = Pal.Text,
                            Font = new Font("Consolas", 10), BorderStyle = BorderStyle.None, Text = summary, SelectionLength = 0 });
                        dialog.Padding = new Padding(S(14));
                        dialog.ShowDialog();
                    }
                }
                catch (Exception x) { Program.Logger.Warn($"Process report: {x.Message}"); }
                finally { if (!report.IsDisposed) { report.Text = "Roblox process report"; report.Enabled = true; } }
            };
            menu.Items.Add(new ToolStripSeparator());
            TrayMulti = new ToolStripMenuItem("Multi Roblox") { CheckOnClick = true, Checked = General.Get<bool>("EnableMultiRbx") };
            TrayMulti.Click += (s, e) => SetMultiRoblox(TrayMulti.Checked);
            TrayStartMin = new ToolStripMenuItem("Start minimized to tray") { CheckOnClick = true, Checked = General.Get<bool>("StartMinimized") };
            TrayStartMin.Click += (s, e) => { General.Set("StartMinimized", TrayStartMin.Checked ? "true" : "false"); IniSettings.Save("SpawnlineSettings.ini"); };
            menu.Items.Add(TrayMulti);
            menu.Items.Add(TrayStartMin);
            menu.Items.Add(new ToolStripSeparator());
            menu.Items.Add("Exit", null, (s, e) => ExitApp());

            Tray = new NotifyIcon { Icon = Icon, Text = "Spawnline", ContextMenuStrip = menu, Visible = true };
            Tray.MouseClick += (s, e) => { if (e.Button == MouseButtons.Left) ShowFromTray(); };
        }

        internal static string BuildProcessReport()
        {
            var players = Process.GetProcessesByName("RobloxPlayerBeta");
            var rows = new List<string>();
            long total = 0;
            try
            {
                var cpu = new Dictionary<int, double>();
                foreach (var p in players)
                    try { cpu[p.Id] = p.TotalProcessorTime.TotalSeconds; }
                    catch (System.ComponentModel.Win32Exception) { }
                    catch (InvalidOperationException) { }
                var clock = Stopwatch.StartNew();
                if (players.Length > 0) Thread.Sleep(2000);
                foreach (var p in players)
                {
                    try
                    {
                        p.Refresh();
                        if (p.HasExited) continue;
                        var started = p.StartTime;
                        var memory = p.WorkingSet64 / 1048576;
                        string usage = cpu.TryGetValue(p.Id, out double first)
                            ? ((p.TotalProcessorTime.TotalSeconds - first) / clock.Elapsed.TotalSeconds / Environment.ProcessorCount).ToString("P1") : "?";
                        string window = p.MainWindowHandle == IntPtr.Zero ? "none found" : "present";
                        rows.Add($"{started:yyyy-MM-dd HH:mm:ss}  {p.Id,7}  {usage,8}  {memory,7}  {window}");
                        total += memory;
                    }
                    catch (System.ComponentModel.Win32Exception) { rows.Add($"Access restricted for PID {p.Id}"); }
                    catch (InvalidOperationException) { } // exited while sampling
                }
            }
            finally { foreach (var p in players) p.Dispose(); }
            rows.Sort(StringComparer.Ordinal);
            return string.Join(Environment.NewLine, new[] {
                $"Roblox players: {rows.Count}    Measured RAM: {total} MB", "",
                "Started locally          PID       CPU   RAM MB  Main window"
            }.Concat(rows).Concat(new[] { "", "Compare start times before and after switching accounts.",
                "A missing window alone does not mean a process is stuck." }));
        }

        private void HideToTray()
        {
            Hide();

            if (!General.Get<bool>("TrayTipShown"))
            {
                General.Set("TrayTipShown", "true");
                IniSettings.Save("SpawnlineSettings.ini");
                Tray.ShowBalloonTip(4000, "Spawnline is still running", "It keeps Multi Roblox working from the tray. Right-click the icon to exit.", ToolTipIcon.Info);
            }
        }

        private void ShowFromTray()
        {
            Show();
            if (WindowState == FormWindowState.Minimized) WindowState = FormWindowState.Normal;
            Activate();
            BringToFront();
        }

        internal void ExitApp() { ReallyExit = true; Close(); }

        // The X button (ini CloseAction): "ask" (default) shows a choice, "tray" keeps Spawnline running in the tray (Multi Roblox, Auto Rejoin, own launcher keep working), "exit" quits.
        internal static string CloseAction { get { string v = General.Exists("CloseAction") ? General.Get<string>("CloseAction") : "ask"; return v == "tray" || v == "exit" ? v : "ask"; } }

        /// <summary>"tray", "exit" or "cancel".</summary>
        string CloseChoice()
        {
            if (CloseAction != "ask") return CloseAction;
            string result = "cancel";
            using (var f = new Form { Text = "Close Spawnline", FormBorderStyle = FormBorderStyle.FixedDialog, MaximizeBox = false, MinimizeBox = false, ShowInTaskbar = false,
                StartPosition = FormStartPosition.CenterParent, BackColor = Pal.Bg, ClientSize = new Size(S(460), S(160)), KeyPreview = true })
            {
                SetDarkBar(f.Handle);
                f.Controls.Add(new Label { Text = "Close Spawnline?", Font = FontTitle, ForeColor = Pal.Text, AutoSize = true, Location = new Point(S(22), S(16)) });
                f.Controls.Add(new Label { Text = "In the background, Multi Roblox, Auto Rejoin and the Roblox launcher keep working. Open it again from the tray icon.",
                    Font = FontBody, ForeColor = Pal.Sub, Location = new Point(S(24), S(54)), Size = new Size(S(414), S(40)) });
                var bg = new ShellButton { Text = "Run in background", Kind = ShellButton.Style.Primary, Size = new Size(S(176), S(36)), Location = new Point(S(24), S(104)) };
                var quit = new ShellButton { Text = "Close completely", Kind = ShellButton.Style.Secondary, Size = new Size(S(160), S(36)), Location = new Point(S(212), S(104)) };
                bg.Click += (s, e) => { result = "tray"; f.Close(); };
                quit.Click += (s, e) => { result = "exit"; f.Close(); };
                f.KeyDown += (s, e) => { if (e.KeyCode == Keys.Escape) f.Close(); else if (e.KeyCode == Keys.Enter) { result = "tray"; f.Close(); } };
                f.Controls.Add(bg); f.Controls.Add(quit);
                f.ShowDialog(Visible ? this : null);
            }
            return result;
        }

        // ---------- Account health ----------
        // Missing, blank or malformed end dates do not invalidate the moderation verdict.
        internal static DateTime? ModerationEnd(JToken token)
        {
            if (token?.Type == JTokenType.Date) return token.Value<DateTime>();
            if (token?.Type != JTokenType.String) return null;
            if (DateTimeOffset.TryParse((string)token, System.Globalization.CultureInfo.InvariantCulture,
                System.Globalization.DateTimeStyles.AssumeUniversal, out var end))
                return end.UtcDateTime;
            return null;
        }

        // Logged out: the cookie no longer authenticates. Banned: Roblox terminated the account (isBanned) or it has an active moderation (not-approved).
        private async void CheckAccountHealth()
        {
            if (CheckingHealth || AccountsList == null) return;
            CheckingHealth = true;
            bool renamed = false;

            try
            {
                int checkedCount = 0;
                var accounts = AccountsList.ToArray();
                foreach (Account a in accounts)
                {
                    try
                    {
                        var state = (Health.Ok, "");

                        var me = await UsersClient.ExecuteAsync(a.MakeRequest("v1/users/authenticated"));
                        if (me.StatusCode == System.Net.HttpStatusCode.Unauthorized) state = (Health.NeedsLogin, "Logged out. Log in again to use this account.");

                        var user = await UsersClient.ExecuteAsync(new RestSharp.RestRequest($"v1/users/{a.UserID}"));
                        string name = user.IsSuccessful ? Obj(user.Content)?.Value<string>("name") : null;
                        if (!string.IsNullOrEmpty(name) && name != a.Username) { a.Username = name; renamed = true; } // the username was changed on Roblox
                        if (user.IsSuccessful && Obj(user.Content)?.Value<bool?>("isBanned") == true)
                            state = (Health.Banned, "Banned (terminated) by Roblox.");
                        else if (state.Item1 == Health.Ok)
                        {
                            var mod = await UsersClient.ExecuteAsync(a.MakeRequest("https://usermoderation.roblox.com/v1/not-approved"));
                            if (mod.IsSuccessful && !string.IsNullOrWhiteSpace(mod.Content) && mod.Content.Trim() != "{}" && Obj(mod.Content) is JObject m && m.HasValues)
                            {
                                string type = m.Value<string>("punishmentTypeDescription") ?? "Moderated";
                                DateTime? end = ModerationEnd(m["endDate"]);
                                state = (Health.Banned, $"{type}{(end.HasValue && end.Value.Year > 2000 ? " until " + end.Value.ToLocalTime().ToString("g") : "")}.");
                            }
                        }

                        if (me.StatusCode != 0 || user.StatusCode != 0) AccountHealth[a.UserID] = state; // 0 = no network: keep the previous verdict
                        checkedCount++;
                    }
                    catch (Exception x)
                    {
                        Program.Logger.Warn($"Account health check skipped one account ({x.GetType().Name}).");
                    }
                }
                Program.Logger.Info($"Account health pass completed: {checkedCount}/{accounts.Length} processed.");
            }
            catch (Exception x) { Program.Logger.Error($"Account health check: {x.Message}"); }
            finally { CheckingHealth = false; }

            if (renamed) SaveAccounts(true);

            AccountsView.Invalidate();
            UpdateCounts();
            UpdateDetail();
        }

        // ---------- Avatars ----------
        private async void LoadHeadshots(bool all = false) // all: also re-check loaded ones, so a changed avatar shows
        {
            if (AccountsList == null) return;
            if (LoadingHeadshots) { HeadshotsAgain = true; return; } // accounts added mid-load get theirs once this run ends
            LoadingHeadshots = true;

            try
            {
                long[] missing = AccountsList.Select(a => a.UserID).Where(id => id > 0 && (all || !Headshots.ContainsKey(id))).Distinct().ToArray();

                for (int i = 0; i < missing.Length; i += 50)
                {
                    string ids = string.Join(",", missing.Skip(i).Take(50));
                    string json = await Http.GetStringAsync($"https://thumbnails.roblox.com/v1/users/avatar-headshot?userIds={ids}&size=150x150&format=Png&isCircular=false");

                    foreach (var item in JObject.Parse(json)["data"] ?? new JArray())
                    {
                        long id = item.Value<long>("targetId");
                        string url = item.Value<string>("imageUrl");
                        if (string.IsNullOrEmpty(url) || (HeadshotUrls.TryGetValue(id, out string had) && had == url && Headshots.ContainsKey(id))) continue; // same picture: no download

                        byte[] bytes = await Http.GetByteArrayAsync(url);
                        using (var ms = new MemoryStream(bytes)) Headshots[id] = new Bitmap(Image.FromStream(ms));
                        HeadshotUrls[id] = url;
                    }
                }
            }
            catch (Exception x) { Program.Logger.Error($"Avatar headshots: {x.Message}"); }
            finally { LoadingHeadshots = false; }
            if (HeadshotsAgain) { HeadshotsAgain = false; LoadHeadshots(); }

            AccountsView.Invalidate();
            DetailAvatar?.Invalidate();
        }
    }

    // Owner-drawn account card for the tile view.
    internal class AccountCardRenderer : AbstractRenderer
    {
        static int S(float v) => AccountManager.S(v);
        internal static Point AccountsHover = new Point(-1, -1); // mouse position in the list, for hover states

        public static Rectangle CardRect(Rectangle tile) => Rectangle.Inflate(tile, -S(7), -S(7));
        public static Rectangle MoreRect(Rectangle tile) { var r = CardRect(tile); return new Rectangle(r.Right - S(14) - S(40), r.Bottom - S(14) - S(30), S(40), S(30)); }
        public static Rectangle PlayRect(Rectangle tile) { var r = CardRect(tile); var m = MoreRect(tile); return new Rectangle(r.X + S(14), m.Y, m.X - S(8) - (r.X + S(14)), m.Height); }

        internal static string Ago(DateTime t)
        {
            var d = DateTime.Now - t;
            return d.TotalHours < 1 ? "just now" : d.TotalDays < 1 ? $"{(int)d.TotalHours}h ago" : d.TotalDays < 60 ? $"{(int)d.TotalDays}d ago" : t.ToString("MMM yyyy");
        }

        public static (string, Color) StatusOf(Account a)
        {
            if (AccountManager.WaitingForWindow.Contains(a.BrowserTrackerID ?? "")) return ("Opening window...", AccountManager.Pal.Amber);
            var p = a.Presence;
            if (p?.userPresenceType != UserPresenceType.InGame && AccountManager.IsRunning(a)) return ("In game", AccountManager.Pal.Green); // its client is open here; Roblox's presence lags
            if (p == null) return ("Offline", AccountManager.Pal.Grey);

            switch (p.userPresenceType)
            {
                case UserPresenceType.InGame: return (string.IsNullOrEmpty(p.lastLocation) ? "In game" : "In game · " + p.lastLocation, AccountManager.Pal.Green);
                case UserPresenceType.Online: return ("Online", AccountManager.Pal.Cyan);
                case UserPresenceType.InStudio: return ("In Studio", AccountManager.Pal.Amber);
                default: return ("Offline", AccountManager.Pal.Grey);
            }
        }

        public static void DrawAvatar(Graphics g, Account a, Rectangle r, bool dot, Color ring)
        {
            g.SmoothingMode = SmoothingMode.AntiAlias;

            if (a != null && AccountManager.Headshots.TryGetValue(a.UserID, out Image img))
            {
                using (var b = new LinearGradientBrush(r, AccountManager.Pal.Panel, AccountManager.Pal.Card, 90f)) g.FillEllipse(b, r);
                using (var clip = new GraphicsPath()) { clip.AddEllipse(r); var old = g.Clip; g.SetClip(clip, CombineMode.Intersect); g.DrawImage(img, r); g.Clip = old; old.Dispose(); }
            }
            else
            {
                using (var b = new LinearGradientBrush(r, AccountManager.Pal.PurpleHi, AccountManager.Pal.PurpleDeep, 45f)) g.FillEllipse(b, r);
                string ini = a == null ? "?" : new string((a.Username ?? "?").Where(char.IsLetterOrDigit).Take(2).ToArray()).ToUpperInvariant();
                using (var f = new Font("Segoe UI Semibold", r.Height * 0.3f, GraphicsUnit.Pixel))
                    TextRenderer.DrawText(g, ini, f, r, Color.White, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding);
            }

            if (dot && a != null)
            {
                int d = Math.Max(S(10), r.Width / 4);
                int c = (int)(r.Width / 2 * 0.62f); // on the circle at 45 degrees, not on the box corner off the avatar
                var dr = new Rectangle(r.X + r.Width / 2 + c - d / 2, r.Y + r.Height / 2 + c - d / 2, d, d);
                using (var b = new SolidBrush(StatusOf(a).Item2)) g.FillEllipse(b, dr);
                using (var p = new Pen(ring, S(2))) g.DrawEllipse(p, dr);
            }
        }

        public override bool RenderItem(DrawListViewItemEventArgs e, Graphics g, Rectangle itemBounds, object rowObject)
        {
            if (!(rowObject is Account a)) return false;

            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.ClearTypeGridFit;
            using (var bg = new SolidBrush(AccountManager.Pal.Bg)) g.FillRectangle(bg, itemBounds);

            bool selected = e.Item.Selected;
            var r = CardRect(itemBounds);
            var health = AccountManager.HealthOf(a).State;
            bool banned = health == AccountManager.Health.Banned, login = health == AccountManager.Health.NeedsLogin;
            Color warn = banned ? AccountManager.Pal.Red : AccountManager.Pal.Amber;

            using (var path = AccountManager.RoundRect(r, S(12)))
            {
                using (var b = new SolidBrush(AccountManager.Pal.Card)) g.FillPath(b, path);
                if (banned || login) // left accent bar, clipped to the card's rounded corners
                {
                    var old = g.Clip; g.SetClip(path, CombineMode.Intersect);
                    using (var b = new SolidBrush(warn)) g.FillRectangle(b, r.X, r.Y, S(4), r.Height);
                    g.Clip = old; old.Dispose(); /* g.Clip hands out a new Region each read */
                }
                Color edge = selected ? AccountManager.Pal.PurpleHi : banned || login ? Color.FromArgb(60, warn) : AccountManager.Pal.Line;
                using (var p = new Pen(edge, selected ? S(2) : 1)) g.DrawPath(p, path);
            }

            var av = new Rectangle(r.X + S(14), r.Y + S(14), S(44), S(44));
            DrawAvatar(g, a, av, false, AccountManager.Pal.Card); // status shows on the row below

            int tx = av.Right + S(10), tw = r.Right - S(12) - tx;
            bool hide = AccountManager.General.Get<bool>("HideUsernames");
            string title = hide ? (string.IsNullOrEmpty(a.Alias) ? "Hidden" : a.Alias) : a.Username;
            string sub = hide || string.IsNullOrEmpty(a.Alias) ? "" : a.Alias;
            var flags = TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix | TextFormatFlags.SingleLine;

            int ty = sub.Length > 0 ? av.Y + S(3) : av.Y + S(12); // no alias: centre the name on the avatar
            TextRenderer.DrawText(g, title, AccountManager.FontBold, new Rectangle(tx, ty, tw, S(20)), AccountManager.Pal.Text, flags);
            if (sub.Length > 0) TextRenderer.DrawText(g, sub, AccountManager.FontSmall, new Rectangle(tx, av.Y + S(23), tw, S(18)), AccountManager.Pal.Sub, flags);

            if (banned) // big diagonal mark over the avatar
                using (var p = new Pen(AccountManager.Pal.Red, S(4))) { var c = Rectangle.Inflate(av, -S(4), -S(4)); g.DrawEllipse(p, c); g.DrawLine(p, c.X + c.Width * 0.15f, c.Y + c.Height * 0.85f, c.Right - c.Width * 0.15f, c.Y + c.Height * 0.15f); }

            var (status, color) = StatusOf(a);
            if (banned || login) { status = banned ? "Banned on Roblox" : "Logged out"; color = warn; }
            else if (status == "Offline" && a.LastUse != default) status = "Offline  ·  used " + Ago(a.LastUse);
            int sy = av.Bottom + S(12);
            using (var b = new SolidBrush(color)) g.FillEllipse(b, r.X + S(15), sy + S(4), S(9), S(9));
            TextRenderer.DrawText(g, status, AccountManager.FontBody, new Rectangle(r.X + S(30), sy - S(1), r.Width - S(44), S(20)), color == AccountManager.Pal.Grey ? AccountManager.Pal.Sub : color, flags);

            var play = PlayRect(itemBounds); var more = MoreRect(itemBounds);
            // Play: soft purple tint, solid on the selected card, so the page isn't a wall of identical buttons.
            bool running = !banned && !login && AccountManager.IsRunning(a); // its client is open: Play would kick it, so the button shows that window instead
            Color tint = banned ? AccountManager.Pal.Grey : login ? AccountManager.Pal.Amber : running ? AccountManager.Pal.Sub : AccountManager.Pal.Purple; // Show is a quiet secondary: the green status line already says In game
            Color tintHi = banned ? AccountManager.Pal.Sub : login ? AccountManager.Pal.Amber : running ? AccountManager.Pal.Sub : AccountManager.Pal.PurpleHi;
            bool solid = selected && !banned && !running; // quiet even when selected: a pale fill looks disabled; the card border shows the selection
            using (var path = AccountManager.RoundRect(play, S(8)))
            {
                // idle: ghost outline, hover: tint, selected: solid, so only the chosen card shouts
                bool hot = play.Contains(AccountsHover);
                if (solid || !banned || hot) using (var b = new SolidBrush(solid ? tint : Color.FromArgb(hot ? 110 : running ? 34 : 70, tint))) g.FillPath(b, path);
                if (!solid) using (var p = new Pen(banned && !hot ? AccountManager.Pal.Line : Color.FromArgb(hot ? 200 : 140, tintHi))) g.DrawPath(p, path);
            }
            Color fg = solid ? (login || running ? Color.FromArgb(0x10, 0x18, 0x14) : Color.White) : banned ? AccountManager.Pal.Sub : login ? AccountManager.Pal.Amber : running ? AccountManager.Pal.Text : Color.FromArgb(0xEC, 0xE6, 0xFF);
            string icon = banned ? "\uE7BA" : login ? "\uE72C" : running ? "\uE8A7" : "\uE768", label = banned ? "Banned" : login ? "Log in again" : running ? "Show" : "Play";
            var tf = TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine | TextFormatFlags.NoPadding;
            int lw = TextRenderer.MeasureText(label, AccountManager.FontBold, Size.Empty, tf).Width, lx = play.X + (play.Width - S(16) - S(8) - lw) / 2;
            TextRenderer.DrawText(g, icon, AccountManager.FontIcon, new Rectangle(lx, play.Y, S(20), play.Height), fg, tf);
            TextRenderer.DrawText(g, label, AccountManager.FontBold, new Rectangle(lx + S(24), play.Y, lw + S(4), play.Height), fg, tf);
            if (more.Contains(AccountsHover)) using (var path = AccountManager.RoundRect(more, S(8))) using (var b = new SolidBrush(AccountManager.Pal.CardHover)) g.FillPath(b, path);
            bool cardHot = r.Contains(AccountsHover);
            TextRenderer.DrawText(g, "\uE712", AccountManager.FontIcon, more, selected || cardHot ? AccountManager.Pal.Text : AccountManager.Pal.Sub, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter);

            return true;
        }
    }

    // Rounded, owner-drawn button used across the shell.
    internal class ShellButton : Control
    {
        public enum Style { Primary, Secondary, Nav, Toggle, Danger, Status, Ghost, Segment }

        public Style Kind = Style.Secondary;
        public bool Active;
        public string SubText = "";
        public string Icon = ""; // Segoe MDL2 Assets glyph
        public string Tip = ""; // name for icon-only buttons (control API)
        public void PerformClick() => OnClick(EventArgs.Empty);
        public Color Accent = AccountManager.Pal.Green;
        public ContentAlignment Align = ContentAlignment.MiddleCenter;
        private bool hover, down;

        public ShellButton()
        {
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint | ControlStyles.ResizeRedraw | ControlStyles.SupportsTransparentBackColor, true);
            BackColor = Color.Transparent;
            Cursor = Cursors.Hand;
            Font = AccountManager.FontBody;
        }

        protected override void OnMouseEnter(EventArgs e) { hover = true; Invalidate(); base.OnMouseEnter(e); }
        protected override void OnMouseLeave(EventArgs e) { hover = down = false; Invalidate(); base.OnMouseLeave(e); }
        protected override void OnMouseDown(MouseEventArgs e) { down = true; Invalidate(); base.OnMouseDown(e); }
        protected override void OnMouseUp(MouseEventArgs e) { down = false; Invalidate(); base.OnMouseUp(e); }
        protected override void OnTextChanged(EventArgs e) { Invalidate(); base.OnTextChanged(e); }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            var r = new RectangleF(0.5f, 0.5f, Width - 1.5f, Height - 1.5f);
            Color fill, border = Color.Empty, fore = AccountManager.Pal.Text;
            Font font = Font;

            switch (Kind)
            {
                case Style.Primary: fill = down ? AccountManager.Pal.PurpleDeep : hover ? AccountManager.Pal.PurpleHi : AccountManager.Pal.Purple; fore = Color.White; font = AccountManager.FontBold; break;
                case Style.Danger: fill = hover ? Color.FromArgb(40, AccountManager.Pal.Red) : Color.Transparent; border = Color.FromArgb(hover ? 140 : 90, AccountManager.Pal.Red); fore = AccountManager.Pal.Red; break;
                case Style.Nav:
                    fill = Active ? Color.FromArgb(56, AccountManager.Pal.Purple) : hover ? AccountManager.Pal.Panel : Color.Transparent;
                    fore = Active || hover ? AccountManager.Pal.Text : Color.FromArgb(0xC6, 0xC6, 0xD6);
                    font = Active ? AccountManager.FontBold : AccountManager.FontBody; break;
                case Style.Toggle:
                    fill = Active ? Color.FromArgb(56, AccountManager.Pal.Purple) : hover ? AccountManager.Pal.CardHover : Color.Transparent;
                    border = Active ? AccountManager.Pal.PurpleHi : AccountManager.Pal.Line; fore = AccountManager.Pal.Text; break;
                case Style.Ghost: fill = down ? AccountManager.Pal.Line : hover ? AccountManager.Pal.CardHover : Color.Transparent; border = AccountManager.Pal.Line; break;
                case Style.Segment: // one option of a segmented control: the track behind it is painted by the parent
                    fill = Active ? AccountManager.Pal.PurpleDeep : hover ? AccountManager.Pal.CardHover : Color.Transparent;
                    fore = Active || hover ? Color.White : Color.FromArgb(0xC6, 0xC6, 0xD6); font = Active ? AccountManager.FontBold : AccountManager.FontBody; break;
                case Style.Status:
                    fill = Color.FromArgb(hover ? 30 : 16, Accent); border = Color.FromArgb(45, Accent); break;
                default: fill = down ? AccountManager.Pal.Line : hover ? AccountManager.Pal.CardHover : AccountManager.Pal.Panel; border = AccountManager.Pal.Line; break;
            }

            float radius = Kind == Style.Status ? 10 : 8;
            using (var path = AccountManager.RoundRect(r, AccountManager.S(radius)))
            {
                if (fill.A > 0) using (var b = new SolidBrush(fill)) g.FillPath(b, path);
                if (!border.IsEmpty) using (var p = new Pen(border)) g.DrawPath(p, path);
            }

            if (Kind == Style.Status)
            {
                int pad = AccountManager.S(12), d = AccountManager.S(9);
                using (var b = new SolidBrush(Accent)) g.FillEllipse(b, pad, pad + AccountManager.S(4), d, d);
                TextRenderer.DrawText(g, Text, AccountManager.FontBold, new Rectangle(pad + d + AccountManager.S(7), pad - AccountManager.S(1), Width - pad * 2, AccountManager.S(20)), Accent, TextFormatFlags.NoPadding | TextFormatFlags.SingleLine);
                TextRenderer.DrawText(g, SubText, AccountManager.FontSmall, new Rectangle(pad, pad + AccountManager.S(22), Width - pad * 2, Height - pad - AccountManager.S(24)), AccountManager.Pal.Sub, TextFormatFlags.WordBreak | TextFormatFlags.NoPadding);
                return;
            }

            if (Kind == Style.Nav && Active)
                using (var b = new SolidBrush(AccountManager.Pal.PurpleHi)) g.FillRectangle(b, 0, AccountManager.S(9), AccountManager.S(3), Height - AccountManager.S(18));

            Color c = Enabled ? fore : AccountManager.Pal.Grey;
            var flags = TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPadding;
            int iconW = Icon.Length > 0 ? AccountManager.S(16) : 0, gap = Icon.Length > 0 && Text.Length > 0 ? AccountManager.S(9) : 0;
            int x = Align == ContentAlignment.MiddleLeft ? AccountManager.S(14) : (Width - iconW - gap - (Text.Length > 0 ? TextRenderer.MeasureText(Text, font, Size.Empty, TextFormatFlags.SingleLine | TextFormatFlags.NoPadding).Width : 0)) / 2; // no EndEllipsis when measuring: it shrinks the result
            if (iconW > 0) TextRenderer.DrawText(g, Icon, AccountManager.FontIcon, new Rectangle(x, 0, iconW + AccountManager.S(4), Height), Kind == Style.Nav && !Active ? AccountManager.Pal.Sub : c, flags);
            TextRenderer.DrawText(g, Text, font, new Rectangle(x + iconW + gap, 0, Math.Max(0, Width - x - iconW - gap), Height), c, flags);
        }
    }

    // Rounded input background that hosts a borderless TextBox.
    // empty state: icon, title and one muted line, centred
    internal class EmptyNote : Label
    {
        public string Icon = "", Title = "";
        static readonly Font Big = new Font("Segoe MDL2 Assets", 22f), Head = new Font("Segoe UI Semibold", 11.5f);
        public EmptyNote() { AutoSize = false; BackColor = AccountManager.Pal.Bg; ForeColor = AccountManager.Pal.Sub; Font = AccountManager.FontBody; DoubleBuffered = true; }
        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics; g.Clear(BackColor.A < 255 ? Parent?.BackColor ?? AccountManager.Pal.Bg : BackColor); // the restyle can make labels transparent: Clear would paint black
            int w = Math.Min(Width - AccountManager.S(40), AccountManager.S(440)), x = (Width - w) / 2;
            var wrap = TextFormatFlags.WordBreak | TextFormatFlags.HorizontalCenter | TextFormatFlags.NoPadding;
            int ih = Big.Height, th = Head.Height, lh = TextRenderer.MeasureText(g, Text, Font, new Size(w, 0), wrap).Height, gap = AccountManager.S(8);
            int y = (Height - (ih + gap + th + AccountManager.S(4) + lh)) / 2;
            TextRenderer.DrawText(g, Icon, Big, new Rectangle(0, y, Width, ih), AccountManager.Pal.Grey, TextFormatFlags.HorizontalCenter);
            TextRenderer.DrawText(g, Title, Head, new Rectangle(0, y += ih + gap, Width, th), AccountManager.Pal.Text, TextFormatFlags.HorizontalCenter);
            TextRenderer.DrawText(g, Text, Font, new Rectangle(x, y + th + AccountManager.S(4), w, lh), ForeColor, wrap);
        }
    }

    internal class RoundBox : Panel
    {
        public Color Outer = Color.Empty; // colour behind the rounded corners when the parent paints its own surface
        public RoundBox()
        {
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint | ControlStyles.ResizeRedraw, true);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
            using (var bg = new SolidBrush(!Outer.IsEmpty ? Outer : Parent?.BackColor ?? AccountManager.Pal.Bg)) e.Graphics.FillRectangle(bg, ClientRectangle);
            using (var path = AccountManager.RoundRect(new RectangleF(0.5f, 0.5f, Width - 1.5f, Height - 1.5f), AccountManager.S(8)))
            {
                using (var b = new SolidBrush(AccountManager.Pal.Panel)) e.Graphics.FillPath(b, path);
                using (var p = new Pen(ContainsFocus ? AccountManager.Pal.PurpleHi : AccountManager.Pal.Line)) e.Graphics.DrawPath(p, path);
            }
        }

        protected override void OnControlAdded(ControlEventArgs e)
        {
            base.OnControlAdded(e);
            e.Control.GotFocus += (s, a) => Invalidate();
            e.Control.LostFocus += (s, a) => Invalidate();
        }
    }

    // Overview list of the last games: thumbnail + name, click puts the place in the launch bar.
    internal class RecentGamesList : Control
    {
        public event Action<Game> Picked;
        static readonly Dictionary<string, Image> Thumbs = new Dictionary<string, Image>();
        static readonly HashSet<string> Loading = new HashSet<string>();
        readonly System.Windows.Forms.Timer refresh = new System.Windows.Forms.Timer { Interval = 1500 };
        int hot = -1;
        int RowH => AccountManager.S(46);

        public RecentGamesList()
        {
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint | ControlStyles.ResizeRedraw, true);
            SetStyle(ControlStyles.SupportsTransparentBackColor, true); BackColor = Color.Transparent;
            refresh.Tick += (s, e) => { if (Visible) Invalidate(); }; // the list fills in while game details load
            refresh.Start();
        }

        List<Game> Games() => (AccountManager.RecentGames ?? new List<Game>()).Where(g => g?.Details != null).Reverse<Game>().Take(Height / RowH).ToList();

        protected override void OnMouseMove(MouseEventArgs e) { int i = e.Y / RowH; if (i >= Games().Count) i = -1; if (i != hot) { hot = i; Cursor = i < 0 ? Cursors.Default : Cursors.Hand; Invalidate(); } base.OnMouseMove(e); }
        protected override void OnMouseLeave(EventArgs e) { hot = -1; Invalidate(); base.OnMouseLeave(e); }
        protected override void OnMouseClick(MouseEventArgs e) { var g = Games(); int i = e.Y / RowH; if (i < g.Count) Picked?.Invoke(g[i]); base.OnMouseClick(e); }

        Image Thumb(string url)
        {
            if (string.IsNullOrEmpty(url)) return null;
            lock (Thumbs) { if (Thumbs.TryGetValue(url, out var img)) return img; if (!Loading.Add(url)) return null; }
            System.Threading.Tasks.Task.Run(() =>
            {
                try { using (var wc = new System.Net.WebClient()) using (var ms = new System.IO.MemoryStream(wc.DownloadData(url))) { var img = new Bitmap(Image.FromStream(ms)); lock (Thumbs) Thumbs[url] = img; /* a copy: FromStream needs its stream for life */ } }
                catch { } // no thumbnail, the row keeps its placeholder
            });
            return null;
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics; g.SmoothingMode = SmoothingMode.AntiAlias;
            var games = Games();
            if (games.Count == 0) { TextRenderer.DrawText(g, "Games you join show up here.", AccountManager.FontSmall, ClientRectangle, AccountManager.Pal.Sub, TextFormatFlags.Left | TextFormatFlags.Top); return; }
            int S8 = AccountManager.S(8);
            for (int i = 0; i < games.Count; i++)
            {
                var row = new Rectangle(0, i * RowH, Width - 1, RowH - AccountManager.S(6));
                using (var path = AccountManager.RoundRect(row, S8)) using (var b = new SolidBrush(i == hot ? AccountManager.Pal.CardHover : AccountManager.Pal.Panel)) g.FillPath(b, path);
                var th = new Rectangle(row.X + AccountManager.S(6), row.Y + AccountManager.S(5), row.Height - AccountManager.S(10), row.Height - AccountManager.S(10));
                using (var path = AccountManager.RoundRect(th, AccountManager.S(6)))
                {
                    var img = Thumb(games[i].ImageUrl);
                    if (img != null) { var old = g.Clip; g.SetClip(path, CombineMode.Intersect); g.DrawImage(img, th); g.Clip = old; old.Dispose(); }
                    else using (var b = new SolidBrush(AccountManager.Pal.Card)) g.FillPath(b, path);
                }
                var tr = new Rectangle(th.Right + AccountManager.S(10), row.Y, row.Right - th.Right - AccountManager.S(16), row.Height);
                TextRenderer.DrawText(g, AccountManager.CleanGameTitle(games[i].Details.name), AccountManager.FontBody, tr, i == hot ? AccountManager.Pal.Text : Color.FromArgb(0xD8, 0xD8, 0xE6),
                    TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.SingleLine | TextFormatFlags.NoPrefix);
            }
        }

        protected override void Dispose(bool disposing) { if (disposing) refresh.Dispose(); base.Dispose(disposing); }
    }

    // Big avatar at the top of the detail panel.
    internal class AvatarBox : Control
    {
        public Account Account;

        public AvatarBox()
        {
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint | ControlStyles.ResizeRedraw | ControlStyles.SupportsTransparentBackColor, true);
            BackColor = Color.Transparent;
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            if (Account == null) return;
            int d = Height - AccountManager.S(4);
            AccountCardRenderer.DrawAvatar(e.Graphics, Account, new Rectangle((Width - d) / 2, AccountManager.S(2), d, d), true, AccountManager.Pal.Side);
        }
    }

    // Restyle for the tool windows: section buttons instead of tabs, dark list headers, no grid lines.
    // repaints a FixedSingle border (drawn by Windows in light grey) in the theme's line colour
    internal class LineBorder : NativeWindow
    {
        [DllImport("user32.dll")] static extern IntPtr GetWindowDC(IntPtr h);
        [DllImport("user32.dll")] static extern int ReleaseDC(IntPtr h, IntPtr dc);
        readonly Control box;
        LineBorder(Control c) { box = c; c.HandleCreated += (s, e) => AssignHandle(c.Handle); c.HandleDestroyed += (s, e) => ReleaseHandle(); if (c.IsHandleCreated) AssignHandle(c.Handle); }
        internal static void Attach(Control c) => new LineBorder(c);
        protected override void WndProc(ref Message m)
        {
            base.WndProc(ref m);
            if (m.Msg != 0x85 && m.Msg != 0x0F) return; // WM_NCPAINT, WM_PAINT
            if ((box is TextBoxBase tb && tb.BorderStyle != BorderStyle.FixedSingle) || (box is Panel pn && pn.BorderStyle != BorderStyle.FixedSingle) || (box is UpDownBase ud && ud.BorderStyle != BorderStyle.FixedSingle)) return; // Box() may strip the border later
            IntPtr dc = GetWindowDC(Handle);
            try { using (var g = Graphics.FromHdc(dc)) using (var p = new Pen(box.Focused ? AccountManager.Pal.Purple : AccountManager.Pal.Line)) g.DrawRectangle(p, 0, 0, box.Width - 1, box.Height - 1); }
            finally { ReleaseDC(Handle, dc); }
        }
    }

    // a server's fill as "8/25" that still sorts by the player count
    internal class Fill : IComparable
    {
        readonly int playing, max;
        public Fill(int playing, int max) { this.playing = playing; this.max = max; }
        public int CompareTo(object o) => o is Fill f ? playing.CompareTo(f.playing) : 1;
        public override string ToString() => max > 0 ? $"{playing}/{max}" : playing.ToString();
    }

    // paints a NumericUpDown's up/down arrows dark, after Windows draws them white
    internal class DarkSpin : NativeWindow
    {
        readonly Control spin;
        DarkSpin(Control c) { spin = c; c.HandleCreated += (s, e) => AssignHandle(c.Handle); c.HandleDestroyed += (s, e) => ReleaseHandle(); if (c.IsHandleCreated) AssignHandle(c.Handle); }
        internal static void Attach(Control c) => new DarkSpin(c);
        protected override void WndProc(ref Message m)
        {
            base.WndProc(ref m);
            if (m.Msg != 0x0F && m.Msg != 0x200 && m.Msg != 0x2A3 && m.Msg != 0x201 && m.Msg != 0x202) return; // paint, mouse move/leave/down/up (Windows repaints the hot arrow then)
            using (var g = spin.CreateGraphics())
            {
                var r = spin.ClientRectangle; int half = r.Height / 2;
                using (var b = new SolidBrush(AccountManager.Pal.Panel)) g.FillRectangle(b, r);
                using (var p = new Pen(AccountManager.Pal.Line)) g.DrawLine(p, 0, 0, 0, r.Height);
                g.SmoothingMode = SmoothingMode.AntiAlias;
                int cx = r.Width / 2, w = Math.Max(3, r.Width / 5);
                using (var p = new Pen(AccountManager.Pal.Sub, 1.4f))
                {
                    g.DrawLines(p, new[] { new PointF(cx - w, half / 2 + 2), new PointF(cx, half / 2 - 1), new PointF(cx + w, half / 2 + 2) });
                    g.DrawLines(p, new[] { new PointF(cx - w, half + half / 2 - 2), new PointF(cx, half + half / 2 + 1), new PointF(cx + w, half + half / 2 - 2) });
                }
            }
        }
    }

    // paints a drop-down list's closed face dark in every state (Windows paints a disabled one system grey)
    internal class DarkCombo : NativeWindow
    {
        readonly ComboBox box; readonly string cue;
        DarkCombo(ComboBox c, string cue) { box = c; this.cue = cue; c.HandleCreated += (s, e) => AssignHandle(c.Handle); c.HandleDestroyed += (s, e) => ReleaseHandle(); c.EnabledChanged += (s, e) => c.Invalidate(); if (c.IsHandleCreated) AssignHandle(c.Handle); }
        internal static void Attach(ComboBox c, string cue = null) => new DarkCombo(c, cue);
        protected override void WndProc(ref Message m)
        {
            base.WndProc(ref m);
            if (m.Msg != 0x0F) return; // WM_PAINT
            using (var g = box.CreateGraphics())
            {
                var r = box.ClientRectangle;
                using (var b = new SolidBrush(AccountManager.Pal.Panel)) g.FillRectangle(b, r);
                if (!(box.Parent is RoundBox)) using (var p = new Pen(box.Focused ? AccountManager.Pal.Purple : AccountManager.Pal.Line)) g.DrawRectangle(p, 0, 0, r.Width - 1, r.Height - 1); // in a frame, the frame draws the edge
                var fg = box.Enabled ? AccountManager.Pal.Text : AccountManager.Pal.Sub;
                bool none = box.SelectedIndex < 0 && !string.IsNullOrEmpty(cue); // nothing picked yet: show the cue text
                TextRenderer.DrawText(g, none ? cue : box.Text, box.Font, new Rectangle(4, 0, r.Width - 22, r.Height), none ? AccountManager.Pal.Sub : fg, TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis);
                g.SmoothingMode = SmoothingMode.AntiAlias;
                int cx = r.Width - 10, cy = r.Height / 2;
                using (var p = new Pen(fg, 1.4f)) g.DrawLines(p, new[] { new PointF(cx - 4, cy - 2), new PointF(cx, cy + 2), new PointF(cx + 4, cy - 2) });
            }
        }
    }

    internal static class ShellSkin
    {
        // an EmptyNote over an empty list, below its column header (which stays usable)
        internal static EmptyNote EmptyOver(BrightIdeasSoftware.ObjectListView lv, string icon, string title, string text)
        {
            lv.EmptyListMsg = "";
            int head = lv.HeaderControl?.ClientRectangle.Height ?? AccountManager.S(28);
            var note = new EmptyNote { Icon = icon, Title = title, Text = text, BackColor = lv.BackColor, Bounds = new Rectangle(0, head, lv.ClientSize.Width, lv.ClientSize.Height - head), Anchor = AnchorStyles.Top | AnchorStyles.Bottom | AnchorStyles.Left | AnchorStyles.Right };
            note.ContextMenuStrip = lv.ContextMenuStrip; /* right-click on the empty list still opens its menu */ lv.Controls.Add(note);
            void Show() => note.Visible = lv.GetItemCount() == 0;
            lv.ItemsChanged += (s, e) => Show(); Show();
            return note;
        }

        // a button row for Rows(): raises the original's Click (PerformClick ignores controls that are not shown)
        internal static ShellButton Act(Button b, string verb, ShellButton.Style kind = ShellButton.Style.Secondary)
        {
            var sb = new ShellButton { Text = verb, Kind = kind };
            sb.Click += (s, e) => typeof(Button).GetMethod("OnClick", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance).Invoke(b, new object[] { EventArgs.Empty });
            return sb;
        }

        // replaces a page of loose native controls with the Settings window's card rows; call before Restyle.
        // The originals leave the page (checkboxes and buttons keep working off-screen), so Restyle skips them.
        internal static void Rows(Control page, params (string Title, string Desc, Control Input)[] rows)
        {
            var flow = new FlowLayoutPanel { FlowDirection = FlowDirection.TopDown, WrapContents = false, AutoScroll = true, Dock = DockStyle.Fill, BackColor = AccountManager.Pal.Bg, Padding = new Padding(AccountManager.S(16), AccountManager.S(14), AccountManager.S(16), AccountManager.S(14)) };
            foreach (Control c in page.Controls.Cast<Control>().ToList()) page.Controls.Remove(c);
            page.Controls.Add(flow);
            foreach (var r in rows)
            {
                if (r.Input?.Parent != null) r.Input.Parent.Controls.Remove(r.Input);
                flow.Controls.Add(new Forms.SettingRow(r.Title, r.Desc, r.Input));
            }
            void Fit() { int w = flow.Width - flow.Padding.Horizontal - SystemInformation.VerticalScrollBarWidth; /* always leave the scrollbar room, or a late scrollbar adds a horizontal one */ foreach (Control c in flow.Controls) c.Width = w; }
            flow.Resize += (s, e) => Fit(); Fit();
        }

        static int S(float v) => AccountManager.S(v);

        public static void Restyle(Form form)
        {
            try
            {
                form.BackColor = AccountManager.Pal.Bg;
                if (form.FormBorderStyle == FormBorderStyle.Sizable && form.Width < S(820) && All(form).Any(c => c is TabControl)) { form.Size = new Size(S(860), S(560)); form.MinimumSize = Size.Empty; }
                if (form.Text == form.GetType().Name) form.Text = System.Text.RegularExpressions.Regex.Replace(form.Text.Replace("Form", ""), "(?<=[a-z])(?=[A-Z])", " ");
                foreach (var tc in All(form).OfType<TabControl>().Where(t => Free(t) || t.Parent is FlowLayoutPanel).ToList()) Tabs(tc);
                foreach (var lv in All(form).OfType<ObjectListView>()) List(lv);
                foreach (var sc in All(form).Where(c => c is ScrollableControl sc2 && sc2.AutoScroll)) // dark scrollbars (not on list views: their dark theme draws column lines in the empty area)
                    if (sc.IsHandleCreated) SetWindowTheme(sc.Handle, "DarkMode_Explorer", null); else sc.HandleCreated += (s2, e2) => SetWindowTheme(((Control)s2).Handle, "DarkMode_Explorer", null);
                foreach (var b in All(form).OfType<Button>().ToList())
                    if ((Free(b) || !(b.Parent is FlowLayoutPanel || b.Parent is TableLayoutPanel)) && b.Text.Trim().Length > 0) Swap(b); // Swap only uses the direct parent's coordinates
                    else if (b.Parent is FlowLayoutPanel flow && b.Text.Trim().Length > 0) // same swap, but the flow keeps the position
                    {
                        var sb = new ShellButton { Text = b.Text, Kind = ShellButton.Style.Secondary, Size = new Size(b.Width, Math.Max(b.Height, S(28))), Margin = b.Margin, Visible = b.Visible, Enabled = b.Enabled };
                        sb.Click += (s2, e2) => typeof(Button).GetMethod("OnClick", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance).Invoke(b, new object[] { EventArgs.Empty }); // PerformClick ignores the hidden original
                        b.EnabledChanged += (s2, e2) => sb.Enabled = b.Enabled; b.TextChanged += (s2, e2) => sb.Text = b.Text;
                        int at = flow.Controls.GetChildIndex(b); flow.Controls.Add(sb); flow.Controls.SetChildIndex(sb, at);
                        b.Visible = false; b.TabStop = false;
                    }
                    else
                    {
                        b.FlatStyle = FlatStyle.Flat; b.FlatAppearance.BorderColor = AccountManager.Pal.Line;
                        b.BackColor = AccountManager.Pal.Panel; b.ForeColor = AccountManager.Pal.Text;
                        b.FlatAppearance.MouseOverBackColor = AccountManager.Pal.CardHover;
                    }
                foreach (var pn in All(form).OfType<Panel>().Where(x => x.BorderStyle == BorderStyle.FixedSingle)) LineBorder.Attach(pn); // white native frame
                foreach (var r in All(form).OfType<RichTextBox>().Where(x => x.Parent != null).ToList()) // the native border is white: drop it and let the parent paint a rounded frame
                {
                    r.BackColor = AccountManager.Pal.Panel; r.ForeColor = AccountManager.Pal.Text; r.BorderStyle = BorderStyle.None;
                    var box = r; var host = r.Parent;
                    r.Bounds = Rectangle.Inflate(r.Bounds, -S(6), -S(6)); // the frame takes the box's bounds, so it never covers neighbours
                    host.Paint += (s2, e2) =>
                    {
                        if (!box.Visible) return;
                        e2.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
                        using (var path = AccountManager.RoundRect(Rectangle.Inflate(box.Bounds, S(6) - 1, S(6) - 1), S(8)))
                        using (var b = new SolidBrush(AccountManager.Pal.Panel)) using (var p = new Pen(box.Focused ? AccountManager.Pal.Purple : AccountManager.Pal.Line)) { e2.Graphics.FillPath(b, path); e2.Graphics.DrawPath(p, path); }
                    };
                    void Redraw(object s2, EventArgs e2) => host.Invalidate(Rectangle.Inflate(box.Bounds, S(7), S(7)));
                    r.GotFocus += Redraw; r.LostFocus += Redraw; r.Resize += Redraw; r.Move += Redraw;
                }
                foreach (var t in All(form).OfType<TextBox>().Where(x => !(x.Parent is NumericUpDown))) { t.BackColor = AccountManager.Pal.Panel; t.ForeColor = AccountManager.Pal.Text; if (t is BorderedTextBox bt) { bt.BorderStyle = BorderStyle.Fixed3D; bt.BorderColor = AccountManager.Pal.Line; } else { t.BorderStyle = BorderStyle.FixedSingle; LineBorder.Attach(t); } } // BorderedTextBox only recolours a 3D border
                // a label sitting just left of a text box becomes that box's placeholder
                foreach (var l in All(form).OfType<Label>().ToList())
                {
                    if (!Free(l)) continue;
                    var t = l.Parent?.Controls.OfType<TextBox>().FirstOrDefault(x => Math.Abs(x.Top - l.Top) < S(14) && x.Left >= l.Right - S(4) && x.Left - l.Right < S(40));
                    if (t != null && !string.IsNullOrWhiteSpace(l.Text)) { Cue(t, l.Text); l.Visible = false; }
                }
                foreach (var t in All(form).OfType<TextBox>().Where(x => x.Name == "OtherPlaceId")) Cue(t, "Other place ID");
                foreach (var t in All(form).OfType<TextBox>().Where(x => x.Name == "Term")) Cue(t, "Search games");
                foreach (var t in All(form).OfType<TextBox>().Where(x => x.Name == "Username" && form.Name == "ServerList")) Cue(t, "Player's username");
                foreach (var t in All(form).OfType<TextBox>().Where(x => !x.Multiline && x.Height < S(30) && Free(x) && !(x.Parent is RoundBox)).ToList()) Box(t);
                foreach (var t in All(form).OfType<TextBox>().Where(x => !x.Multiline && x.Height < S(30) && x.Parent is FlowLayoutPanel).ToList()) BoxInFlow(t); // same frame, keeping the flow order
                foreach (var n in All(form).OfType<NumericUpDown>().Where(x => Free(x) && !(x.Parent is RoundBox)).ToList()) Stepper(n);
                foreach (var n in All(form).OfType<NumericUpDown>().Where(x => !(x.Parent is RoundBox))) { n.BackColor = AccountManager.Pal.Panel; n.ForeColor = AccountManager.Pal.Text; n.BorderStyle = BorderStyle.FixedSingle; LineBorder.Attach(n); if (n.Controls.Count > 0) DarkSpin.Attach(n.Controls[0]); } // native arrows are white; inside layout panels only recolour
                foreach (var cbx in All(form).OfType<ComboBox>().ToList()) { string cue = cbx.SelectedIndex < 0 ? cbx.Text : null; if (cbx.DropDownStyle == ComboBoxStyle.DropDown && cbx.Items.Count > 0) cbx.DropDownStyle = ComboBoxStyle.DropDownList; /* a fixed choice: the editable box stays white */ cbx.FlatStyle = FlatStyle.Flat; cbx.BackColor = AccountManager.Pal.Panel; cbx.ForeColor = AccountManager.Pal.Text; if (cbx.DropDownStyle == ComboBoxStyle.DropDownList) { DarkCombo.Attach(cbx, cue); if (Free(cbx) && !(cbx.Parent is RoundBox)) BoxCombo(cbx); } }
                foreach (var c in All(form).OfType<CheckBox>().Where(x => x.Appearance == Appearance.Normal).ToList()) Check(c); // paint-only, so safe inside layout panels too
            }
            catch (Exception x) { Program.Logger.Error($"Restyle {form.Name}: {x.Message}"); }
        }

        [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern IntPtr SendMessage(IntPtr h, int msg, IntPtr w, string l);
        [DllImport("uxtheme.dll", CharSet = CharSet.Unicode)] internal static extern int SetWindowTheme(IntPtr h, string app, string id);
        static void Cue(TextBox t, string text) => AccountManager.Placeholder(t, text);

        // rounded button drawn over the original, which keeps its click, Visible and Enabled logic
        static void Swap(Button b)
        {
            if (b.Parent == null) return;
            var sb = new ShellButton { Text = b.Text == "L" ? "Open logs" : b.Text, Kind = (b.Tag as string) == "danger" ? ShellButton.Style.Danger : ShellButton.Style.Secondary, Anchor = b.Anchor, Visible = b.Visible, Enabled = b.Enabled, Name = b.Name + "Shell" };
            int w = Math.Max(b.Width, TextRenderer.MeasureText(sb.Text, AccountManager.FontBody).Width + S(28)), h = Math.Max(b.Height, S(32));
            int x = (b.Anchor & AnchorStyles.Right) != 0 && (b.Anchor & AnchorStyles.Left) == 0 ? Math.Min(b.Right, b.Parent.ClientSize.Width - S(8)) - w : b.Left; // right-anchored buttons grow leftwards
            sb.Bounds = new Rectangle(x, b.Top + (b.Height - h) / 2, w, h);
            if (x == b.Left && w > b.Width) // push same-row neighbours right so the wider button does not cover them
                foreach (Control c in b.Parent.Controls) { if (c != b && c != sb && Math.Abs(c.Top - b.Top) < S(14) && c.Left >= b.Right - S(2) && (c.Anchor & AnchorStyles.Right) == 0) c.Left += w - b.Width + S(8); }
            else if (x < b.Left) MakeRoom(b.Parent, b.Top, b.Left, x, b, sb);
            sb.Click += (s, e) => b.PerformClick();
            b.VisibleChanged += (s, e) => sb.Visible = b.Visible;
            b.EnabledChanged += (s, e) => sb.Enabled = b.Enabled;
            b.TextChanged += (s, e) => sb.Text = b.Text == "L" ? "Open logs" : b.Text;
            b.Parent.Controls.Add(sb); sb.BringToFront();
            b.Size = Size.Empty; b.TabStop = false; // the original keeps its logic but stays hidden
        }

        // a control grew leftwards from oldLeft to newLeft: move the right-anchored controls on its left in the same row together
        static void MakeRoom(Control parent, int top, int oldLeft, int newLeft, params Control[] skip)
        {
            var row = parent.Controls.Cast<Control>().Where(c => !skip.Contains(c) && Math.Abs(c.Top - top) < S(14) && c.Right <= oldLeft + S(2) && (c.Anchor & AnchorStyles.Right) != 0).ToList();
            int shift = row.Count == 0 ? 0 : row.Max(c => c.Right) - (newLeft - S(8));
            if (shift > 0) foreach (var c in row)
            {
                if ((c.Anchor & AnchorStyles.Left) != 0) c.Width = Math.Max(S(60), c.Width - shift); // stretching box: shrink, never slide off the left edge
                else c.Left -= shift;
            }
        }

        // number box as a rounded [-  n  +] stepper; the native spinner is white and tiny
        static void Stepper(NumericUpDown nu)
        {
            var parent = nu.Parent; int h = S(32), w = Math.Max(nu.Width, S(96));
            bool right = (nu.Anchor & AnchorStyles.Right) != 0 && (nu.Anchor & AnchorStyles.Left) == 0;
            int x = right ? nu.Right - w : nu.Left;
            var host = new RoundBox { Anchor = nu.Anchor, Bounds = new Rectangle(x, nu.Top + (nu.Height - h) / 2, w, h), Outer = parent.BackColor };
            if (right && x < nu.Left) MakeRoom(parent, nu.Top, nu.Left, x, nu, host);
            parent.Controls.Add(host); host.BringToFront();
            int spin = nu.Controls[0].Width; nu.Controls[0].Visible = false;
            nu.Parent = host; nu.BorderStyle = BorderStyle.None; nu.TextAlign = HorizontalAlignment.Center;
            nu.BackColor = AccountManager.Pal.Panel; nu.ForeColor = AccountManager.Pal.Text; nu.Font = AccountManager.FontBody;
            nu.Anchor = AnchorStyles.Left | AnchorStyles.Top;
            nu.Bounds = new Rectangle(S(28), 0, w - S(56) + spin, nu.PreferredHeight); // hidden spinner strip tucks under +
            nu.Top = (h - nu.Height) / 2 + S(3); // the edit text sits high inside a borderless number box
            ShellButton Step(string glyph, int sign, int bx)
            {
                var b = new ShellButton { Icon = glyph, Text = "", Tip = sign < 0 ? "Decrease" : "Increase", Kind = ShellButton.Style.Nav, Size = new Size(S(24), S(24)), Location = new Point(bx, (h - S(24)) / 2) };
                b.Click += (s, e) => { if (nu.Enabled) nu.Value = Math.Max(nu.Minimum, Math.Min(nu.Maximum, nu.Value + sign * nu.Increment)); };
                return b;
            }
            host.Controls.Add(Step("\uE738", -1, S(4)));
            var plus = Step("\uE710", 1, w - S(28)); host.Controls.Add(plus); plus.BringToFront();
        }

        // native check box drawn as the app's rounded check
        static readonly Font CheckGlyph = new Font("Segoe MDL2 Assets", 8f); // one font for every paint, not a new GDI handle each time
        static void Check(CheckBox cb)
        {
            cb.ForeColor = AccountManager.Pal.Text; cb.FlatStyle = FlatStyle.Flat; cb.FlatAppearance.BorderSize = 0;
            int need = S(14) + S(6) + TextRenderer.MeasureText(cb.Text, cb.Font).Width + S(2);
            cb.AutoSize = false; cb.Width = Math.Max(cb.Width, need); // never cut the label short
            cb.Paint += (s, e) => // paint the whole control: no native glyph pixels left over
            {
                var g = e.Graphics; g.SmoothingMode = SmoothingMode.AntiAlias;
                g.Clear(cb.Parent?.BackColor ?? AccountManager.Pal.Bg);
                int box = S(14), y = (cb.Height - box) / 2;
                using (var path = AccountManager.RoundRect(new RectangleF(0.5f, y + 0.5f, box - 1, box - 1), S(4)))
                {
                    using (var f = new SolidBrush(cb.Checked ? (cb.Enabled ? AccountManager.Pal.Purple : AccountManager.Pal.Line) : AccountManager.Pal.Panel)) g.FillPath(f, path);
                    using (var p = new Pen(cb.Checked ? AccountManager.Pal.PurpleHi : AccountManager.Pal.Grey)) g.DrawPath(p, path);
                }
                if (cb.Checked) TextRenderer.DrawText(g, "\uE73E", CheckGlyph, new Rectangle(0, y, box, box), Color.White, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding);
                TextRenderer.DrawText(g, cb.Text, cb.Font, new Rectangle(box + S(6), 0, cb.Width - box - S(6), cb.Height), cb.Enabled ? AccountManager.Pal.Text : AccountManager.Pal.Grey, TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine | TextFormatFlags.EndEllipsis);
            };
        }

        // text box inside a rounded field like the main window's
        static void BoxInFlow(TextBox t)
        {
            var parent = t.Parent; int index = parent.Controls.GetChildIndex(t), h = S(32);
            var host = new RoundBox { Size = new Size(t.Width, h), Margin = new Padding(t.Margin.Left, S(2), t.Margin.Right, S(4)), Outer = parent.BackColor };
            host.Visible = Own(t);
            parent.Controls.Add(host); parent.Controls.SetChildIndex(host, index);
            t.BorderStyle = BorderStyle.None; t.Parent = host; t.AutoSize = false;
            t.Bounds = new Rectangle(S(8), (h - t.PreferredHeight) / 2, host.Width - S(16), t.PreferredHeight + S(3));
            t.Anchor = AnchorStyles.Left | AnchorStyles.Right | AnchorStyles.Top;
            t.VisibleChanged += (s, e) => host.Visible = Own(t);
            parent.BackColorChanged += (s, e) => { host.Outer = parent.BackColor; host.Invalidate(); }; // the restyle colours the panel after this
        }

        // fixed-choice combo in the same rounded frame as the text boxes
        // the control's own Visible flag: .Visible is false on hidden tab pages or before the form shows
        static readonly System.Reflection.MethodInfo GetState = typeof(Control).GetMethod("GetState", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance);
        static bool Own(Control c) => (bool)GetState.Invoke(c, new object[] { 2 }); // STATE_VISIBLE

        static void BoxCombo(ComboBox c)
        {
            var parent = c.Parent; int h = S(32);
            var host = new RoundBox { Anchor = c.Anchor, Bounds = new Rectangle(c.Left, c.Top + (c.Height - h) / 2, c.Width, h), Outer = parent.BackColor };
            parent.Controls.Add(host); host.BringToFront();
            c.Parent = host; c.Anchor = AnchorStyles.Left | AnchorStyles.Right | AnchorStyles.Top;
            c.Bounds = new Rectangle(S(4), (h - c.Height) / 2, host.Width - S(8), c.Height);
            c.GotFocus += (s, e) => host.Invalidate(); c.LostFocus += (s, e) => host.Invalidate();
            host.Visible = Own(c); c.VisibleChanged += (s, e) => host.Visible = Own(c);
            parent.BackColorChanged += (s, e) => { host.Outer = parent.BackColor; host.Invalidate(); };
        }

        static void Box(TextBox t)
        {
            var parent = t.Parent; int h = S(32);
            var host = new RoundBox { Anchor = t.Anchor, Bounds = new Rectangle(t.Left, t.Top + (t.Height - h) / 2, t.Width, h), Outer = parent.BackColor };
            parent.Controls.Add(host); host.BringToFront();
            t.BorderStyle = BorderStyle.None; t.Parent = host;
            t.Anchor = AnchorStyles.Left | AnchorStyles.Right | AnchorStyles.Top;
            t.AutoSize = false; // a borderless box is exactly one font tall, which clips the placeholder's descenders
            t.Bounds = new Rectangle(S(8), (h - t.PreferredHeight) / 2, host.Width - S(16), t.PreferredHeight + S(3));
        }

        // only move controls whose parent places them by coordinates; layout panels would shuffle them
        static bool Free(Control c)
        {
            if (c.Parent == null || c.Parent is NumericUpDown) return false;
            for (var p = c.Parent; p != null; p = p.Parent) if (p is TableLayoutPanel || p is FlowLayoutPanel) return false;
            return true;
        }

        static IEnumerable<Control> All(Control root) { foreach (Control c in root.Controls) { yield return c; foreach (var d in All(c)) yield return d; } }

        static void Tabs(TabControl tc)
        {
            // hide the native tab headers, drive the pages from a row of toggle buttons
            tc.Appearance = TabAppearance.FlatButtons; tc.ItemSize = new Size(0, 1); tc.SizeMode = TabSizeMode.Fixed;
            var strip = new Panel { Dock = DockStyle.Top, Height = S(52), BackColor = AccountManager.Pal.Bg };
            var track = new FlowLayoutPanel { AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, WrapContents = false, Padding = new Padding(S(4)), Location = new Point(S(12), S(10)), BackColor = AccountManager.Pal.Bg };
            track.Paint += (s, e) => { e.Graphics.SmoothingMode = SmoothingMode.AntiAlias; using (var path = AccountManager.RoundRect(new RectangleF(0.5f, 0.5f, track.Width - 1.5f, track.Height - 1.5f), S(10))) { using (var b = new SolidBrush(AccountManager.Pal.Panel)) e.Graphics.FillPath(b, path); using (var p = new Pen(AccountManager.Pal.Line)) e.Graphics.DrawPath(p, path); } };
            strip.Controls.Add(track);
            var buttons = new List<ShellButton>();
            foreach (TabPage page in tc.TabPages)
            {
                page.BackColor = AccountManager.Pal.Bg;
                var b = new ShellButton { Text = page.Text, Kind = ShellButton.Style.Segment, Height = S(30), Margin = new Padding(0, 0, S(2), 0) };
                b.Width = TextRenderer.MeasureText(page.Text, AccountManager.FontBold).Width + S(28);
                var target = page;
                b.Click += (s, e) => tc.SelectedTab = target;
                buttons.Add(b); track.Controls.Add(b);
            }
            // hide the tab chrome (header strip and border): only the page area stays visible
            void Clip() { var d = tc.DisplayRectangle; d.Inflate(1, 1); var prev = tc.Region; tc.Region = new Region(d); prev?.Dispose(); }
            tc.Resize += (s, e) => { Clip(); if (tc.IsHandleCreated) tc.BeginInvoke((Action)Clip); }; Clip(); // again after layout: DisplayRectangle lags the new size, which left the page clipped
            void Sync() { for (int i = 0; i < buttons.Count; i++) { buttons[i].Active = tc.SelectedIndex == i; buttons[i].Invalidate(); } }
            tc.SelectedIndexChanged += (s, e) => Sync();
            Sync();
            var parent = tc.Parent; int index = parent.Controls.GetChildIndex(tc);
            if (tc.Dock == DockStyle.Fill)
            {
                parent.Controls.Add(strip);
                parent.Controls.SetChildIndex(strip, index + 1); // docks before the fill control
            }
            else if (parent is FlowLayoutPanel) // tabs in a flow panel: the strip goes in the flow just before them
            {
                strip.Dock = DockStyle.None; track.Location = new Point(0, S(2)); strip.BackColor = track.BackColor = (parent.Parent ?? parent).BackColor; // the colour around the flow, not its own darker fill
                strip.Size = new Size(track.PreferredSize.Width, S(40)); strip.Margin = new Padding(tc.Margin.Left, tc.Margin.Top, tc.Margin.Right, 0);
                tc.Margin = new Padding(tc.Margin.Left, 0, tc.Margin.Right, tc.Margin.Bottom);
                parent.Controls.Add(strip); parent.Controls.SetChildIndex(strip, index);
                if (!parent.AutoSize) parent.Height += strip.Height + strip.Margin.Top; // a fixed-height flow would push the page's bottom buttons out of sight
            }
            else if (tc.Dock == DockStyle.None) // nested tabs: the strip takes the header's place
            {
                strip.Dock = DockStyle.None; track.Location = new Point(0, S(2)); strip.BackColor = track.BackColor = parent.BackColor;
                strip.Bounds = new Rectangle(tc.Left, tc.Top, tc.Width, S(40)); strip.Anchor = tc.Anchor & (AnchorStyles.Left | AnchorStyles.Right | AnchorStyles.Top);
                int shift = tc.DisplayRectangle.Top; // native header height
                tc.Top += strip.Height - shift; tc.Height -= strip.Height - shift;
                parent.Controls.Add(strip); strip.BringToFront();
            }
        }

        static void List(ObjectListView lv)
        {
            lv.GridLines = false;
            lv.FullRowSelect = true;
            lv.BorderStyle = BorderStyle.None;
            lv.BackColor = AccountManager.Pal.Panel; lv.ForeColor = AccountManager.Pal.Text;
            lv.UseAlternatingBackColors = true; lv.AlternateRowBackColor = AccountManager.Pal.Card;
            lv.SelectedBackColor = AccountManager.Pal.Purple; lv.SelectedForeColor = Color.White;
            lv.UnfocusedSelectedBackColor = AccountManager.Pal.PurpleDeep; lv.UnfocusedSelectedForeColor = Color.White;
            if (lv.View == View.Details) lv.RowHeight = S(30);
            lv.UseHotItem = true; lv.HotItemStyle = new HotItemStyle { BackColor = AccountManager.Pal.CardHover, ForeColor = AccountManager.Pal.Text };
            foreach (var c in lv.AllColumns)
            {
                if (new[] { "Playing", "Ping", "Players", "Plays", "Visits", "Like %" }.Contains(c.Text)) { c.TextAlign = HorizontalAlignment.Right; c.HeaderTextAlign = HorizontalAlignment.Right; }
                if (c.Text == "Ping") c.AspectToStringConverter = v => v == null ? "" : $"{v} ms";
                if (c.Text == "Playing" && lv.Name == "ServerListView") c.AspectGetter = r => r is ServerData d ? new Fill(d.playing, d.maxPlayers) : null; // "8/25", still sorts by players
                if (c.Text == "Region") c.IsVisible = false; // the region lookup behind it no longer returns data
            }
            lv.HeaderUsesThemes = false;
            lv.EmptyListMsg = lv.Name == "ServerListView" ? "No servers yet. Press Refresh to load them." : lv.Name == "FavoritesListView" ? "No favorites yet. Press Add current game." : "Nothing here yet.";
            lv.EmptyListMsgFont = AccountManager.FontBody;
            if (lv.EmptyListMsgOverlay is TextOverlay to) { to.TextColor = AccountManager.Pal.Sub; to.BackColor = Color.Empty; to.BorderWidth = 0; } // no pill behind the words
            var cols = lv.AllColumns.Where(c => c.IsVisible).ToList();
            if (cols.Count > 0 && !cols.Any(c => c.FillsFreeSpace)) (cols.FirstOrDefault(c => !string.IsNullOrWhiteSpace(c.Text)) ?? cols[0]).FillsFreeSpace = true; // a named column, not a checkbox column; no white header gap after the last column
            foreach (var c in cols) c.MinimumWidth = Math.Max(c.MinimumWidth, TextRenderer.MeasureText(c.Text ?? "", AccountManager.FontCaps).Width + S(24));
            lv.RebuildColumns();
            var hs = new HeaderFormatStyle();
            hs.SetBackColor(AccountManager.Pal.Side); hs.SetForeColor(AccountManager.Pal.Sub);
            hs.Normal.FrameWidth = hs.Hot.FrameWidth = hs.Pressed.FrameWidth = 0; // flat header, no cell boxes
            hs.Hot.BackColor = AccountManager.Pal.CardHover; hs.Hot.ForeColor = AccountManager.Pal.Text;
            hs.SetFont(AccountManager.FontCaps);
            lv.HeaderFormatStyle = hs;
            lv.Invalidate();
        }
    }
}
