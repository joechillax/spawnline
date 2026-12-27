using Newtonsoft.Json;
using RBX_Alt_Manager.Forms;
using System;
using System.Collections.Generic;
using System.Collections.Specialized;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Linq;
using System.Net;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Windows.Forms;

namespace RBX_Alt_Manager.Classes
{
    // Local control API for the Spawnline MCP server (mcp/spawnline_mcp.py) and Auto Rejoin Scripts (rejoin-scripts/spawnline.py):
    // read, click, screenshot, launch and close clients without moving the user's mouse. Off unless Settings > Developer >
    // "Allow Claude control" or Settings > Auto Rejoin Scripts is on. localhost only, and every call must send the token
    // stored in spawnline-control.token next to the exe. It never logs in, reads cookies or touches the Roblox process itself.
    internal static class ControlServer
    {
        public const int Port = 7964;
        static HttpListener Listener;
        static string Token;
        public static string TokenPath => Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "spawnline-control.token");
        public static bool Running => Listener?.IsListening == true;

        public static void Start()
        {
            if (Running) return;
            try
            {
                Token = File.Exists(TokenPath) ? File.ReadAllText(TokenPath).Trim('\0', ' ', '\r', '\n') : "";
                if (Token.Length < 32) { Token = Guid.NewGuid().ToString("N") + Guid.NewGuid().ToString("N"); Utilities.WriteFileSafe(TokenPath, Token); }
                Listener = new HttpListener();
                Listener.Prefixes.Add($"http://localhost:{Port}/");
                Listener.Start();
                new Thread(Loop) { IsBackground = true, Name = "Spawnline control" }.Start();
            }
            catch (Exception x) { Program.Logger.Error($"Control server: {x.Message}"); Listener = null; }
        }

        public static void Stop() { try { Listener?.Stop(); Listener?.Close(); } catch { } Listener = null; }

        public static bool Wanted => On("ClaudeControl") || On("RejoinScripts");
        static bool On(string key) => AccountManager.General.Exists(key) && AccountManager.General.Get<bool>(key);

        /// <summary>Run the API while Claude control or Auto Rejoin Scripts needs it.</summary>
        public static void Sync() { if (Wanted) Start(); else Stop(); }

        internal static string CurrentToken { get { Start(); return Token; } }

        static void Loop()
        {
            while (Running)
            {
                HttpListenerContext ctx;
                try { ctx = Listener.GetContext(); } catch { return; }
                ThreadPool.QueueUserWorkItem(_ => Handle(ctx));
            }
        }

        static void Handle(HttpListenerContext ctx)
        {
            object result;
            int code = 200;
            try
            {
                if (ctx.Request.Headers["X-Spawnline-Token"] != Token) { code = 401; result = new { error = "bad token" }; }
                else result = Route(ctx.Request.Url.AbsolutePath.Trim('/').ToLowerInvariant(), Utf8Query(ctx.Request.Url.Query)); // Request.QueryString decodes with the ANSI code page: "…" became "â€¦"
            }
            catch (Exception x) { code = 500; result = new { error = x.Message }; }

            var bytes = Encoding.UTF8.GetBytes(JsonConvert.SerializeObject(result));
            try { ctx.Response.StatusCode = code; ctx.Response.ContentType = "application/json"; ctx.Response.OutputStream.Write(bytes, 0, bytes.Length); ctx.Response.Close(); } catch { }
        }

        static AccountManager Main => AccountManager.Instance;
        static T UI<T>(Func<T> f) => (T)Main.Invoke(f);

        static Form FindForm(string window) => Application.OpenForms.Cast<Form>().Where(f => f.Visible)
            .FirstOrDefault(f => string.IsNullOrEmpty(window) ? f == Main : string.Equals(f.Text, window, StringComparison.OrdinalIgnoreCase)) ?? throw new Exception($"no open window '{window}'");

        static IEnumerable<Control> All(Control root) { foreach (Control c in root.Controls) { yield return c; foreach (var d in All(c)) yield return d; } }

        static string Label(Control c) => c is SettingRow r ? r.Title : c is ShellButton b && b.Text.Length == 0 ? b.Tip : c.Text;

        static System.Collections.Specialized.NameValueCollection Utf8Query(string query) => System.Web.HttpUtility.ParseQueryString(query ?? "", Encoding.UTF8);

        static object Route(string path, System.Collections.Specialized.NameValueCollection q)
        {
            switch (path)
            {
                case "state": return UI(() => Main.ControlState());
                case "tile": return UI(() => (object)new { tiled = Main.TileRobloxWindows(true) });
                case "clients": return Clients();
                case "launch": return Launch(q);
                case "kill": return Kill(q);
                case "notify": return Notify(q["text"]);
                case "showclient": return UI(() => Main.ControlShowClient(q["account"] ?? throw new Exception("account missing")));
                case "clientshot":
                    {
                        var h = UI(() => Main.ClientWindow(q["account"] ?? throw new Exception("account missing")));
                        return new { account = q["account"], png = Capture(h) };
                    }
                case "settings":
                    return UI(() => (object)AccountManager.General.Properties.ToDictionary(p => p.Name, p => (object)p.Value));
                case "setsetting":
                    return UI(() =>
                    {
                        string key = q["key"] ?? throw new Exception("key missing"), value = q["value"] ?? throw new Exception("value missing");
                        if (key == "ClaudeControl") throw new Exception("turn Claude control off from Settings only");
                        string now = AccountManager.General.Exists(key) ? AccountManager.General.Get(key) : null;
                        bool isBool(string v) => v == "true" || v == "false";
                        if (now != null && isBool(now) && !isBool(value)) throw new Exception($"{key} takes true or false");
                        if (now != null && long.TryParse(now, out _) && !long.TryParse(value, out _)) throw new Exception($"{key} takes a number");
                        AccountManager.General.Set(key, value); AccountManager.IniSettings.Save("SpawnlineSettings.ini");
                        return (object)new { set = key, value };
                    });
                case "move": return UI(() => Main.ControlMove(q["account"] ?? throw new Exception("account missing"), int.Parse(q["position"] ?? throw new Exception("position missing"))));
                case "log":
                    {
                        int n = Math.Max(1, Math.Min(200, int.TryParse(q["lines"], out var l) ? l : 40));
                        string logFile = System.IO.Path.Combine(Environment.CurrentDirectory, "log.txt");
                        using (var fs = new System.IO.FileStream(logFile, System.IO.FileMode.Open, System.IO.FileAccess.Read, System.IO.FileShare.ReadWrite)) using (var r = new System.IO.StreamReader(fs))
                            return r.ReadToEnd().Split('\n').Select(x => x.TrimEnd('\r')).Where(x => x.Length > 0).Reverse().Take(n).Reverse().ToList();
                    }
                case "accounts": return UI(() => Main.ControlAccounts());
                case "windows": return UI(() => Application.OpenForms.Cast<Form>().Where(f => f.Visible).Select(f => new { title = f.Text, main = f == Main }).ToList());
                case "controls":
                    return UI(() => All(FindForm(q["window"])).Where(c => c.Visible && !(c.Parent is NumericUpDown) && (c is ShellButton || c is Button || c is CheckBox || c is SettingRow || c is TextBoxBase || c is NumericUpDown))
                        .Select(c => new
                        {
                            kind = c is SettingRow r ? (r.IsToggle ? "toggle" : "setting") : c is TextBoxBase || c is NumericUpDown ? "input" : "button",
                            text = Label(c),
                            name = c.Name,
                            value = c is SettingRow r2 && r2.IsToggle ? (object)r2.On : c is TextBoxBase || c is NumericUpDown ? c.Text : null,
                            enabled = c.Enabled,
                        }).Where(c => !string.IsNullOrEmpty(c.text) || !string.IsNullOrEmpty(c.name)).ToList());
                case "click":
                    return UI(() =>
                    {
                        string text = q["text"] ?? q["name"] ?? throw new Exception("text missing"); // name: the control's Name, for buttons whose text changes
                        var c = All(FindForm(q["window"])).FirstOrDefault(x => x.Visible && (q["name"] != null ? x.Name == q["name"] : string.Equals(Label(x), text, StringComparison.OrdinalIgnoreCase)) && (x is ShellButton || x is Button || x is CheckBox || x is SettingRow))
                            ?? throw new Exception($"no visible button or setting '{text}'");
                        if (!c.Enabled) throw new Exception($"'{text}' is disabled");
                        switch (c) { case ShellButton b: b.PerformClick(); break; case Button b: b.PerformClick(); break; case CheckBox cb: cb.Checked = !cb.Checked; break; case SettingRow r: r.Activate(); break; }
                        return (object)new { clicked = text };
                    });
                case "settext":
                    return UI(() =>
                    {
                        string name = q["name"] ?? throw new Exception("name missing");
                        var c = All(FindForm(q["window"])).FirstOrDefault(x => (x is TextBoxBase || x is NumericUpDown) && (string.Equals(x.Name, name, StringComparison.OrdinalIgnoreCase) || x.Parent is RoundBox && x.Parent.Parent is SettingRow r && string.Equals(r.Title, name, StringComparison.OrdinalIgnoreCase)))
                            ?? throw new Exception($"no input '{name}'");
                        if (c is NumericUpDown nu) nu.Value = Math.Max(nu.Minimum, Math.Min(nu.Maximum, decimal.Parse(q["text"] ?? "0")));
                        else c.Text = q["text"] ?? "";
                        if (q["commit"] == "true") { var f = c.FindForm(); if (f != null) { f.ActiveControl = c; f.ActiveControl = null; } } // fires Leave, like tabbing out
                        return (object)new { set = name, value = c.Text };
                    });
                case "scrollto": // MCP: scroll a window so a setting or button is visible before a screenshot
                    return UI(() =>
                    {
                        string text = q["text"] ?? throw new Exception("text missing");
                        var c = All(FindForm(q["window"])).FirstOrDefault(x => x.Visible && string.Equals(Label(x), text, StringComparison.OrdinalIgnoreCase)) ?? throw new Exception($"no visible control '{text}'");
                        for (var p = c.Parent; p != null; p = p.Parent)
                            if (p is ScrollableControl sc && sc.AutoScroll) { sc.ScrollControlIntoView(c); break; }
                        return (object)new { scrolled = text };
                    });
                case "select":
                    return UI(() => Main.ControlSelect((q["accounts"] ?? "").Split(new[] { ',' }, StringSplitOptions.RemoveEmptyEntries).Select(s => s.Trim()).ToList()));
                case "menu":
                    return UI(() =>
                    {
                        // menu items of the main window's context menus (••• card menu, Add account ▾, Open in browser ▾)
                        var items = Application.OpenForms.Cast<Form>().SelectMany(f => f.GetType().GetFields(System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Public)
                            .Select(x => x.GetValue(f))).OfType<ContextMenuStrip>().SelectMany(m => Items(m.Items)).Where(i => i.Available || i.Owner is ContextMenuStrip).ToList();
                        string text = q["text"];
                        if (text != null && AccountManager.MenuRenames.TryGetValue(text, out var renamed)) text = renamed; // old names still work
                        if (string.IsNullOrEmpty(text)) return (object)items.Select(i => Clean(i.Text)).Where(t => t.Length > 0).Distinct().ToList();
                        var item = items.FirstOrDefault(i => string.Equals(Clean(i.Text).TrimEnd('…'), text.TrimEnd('…'), StringComparison.OrdinalIgnoreCase)) ?? throw new Exception($"no menu item '{text}'"); // "Quick login" finds "Quick login…"
                        if (!item.Enabled) throw new Exception($"'{text}' is disabled");
                        item.PerformClick();
                        return new { clicked = Clean(item.Text) };
                    });
                case "exit": // quit Spawnline (installs and tests; the tray "Exit" item does the same)
                    return UI(() => { Main.BeginInvoke((Action)Main.ExitApp); return (object)new { exiting = true }; });
                case "close":
                    return UI(() => { var f = FindForm(q["window"]); if (f == Main) throw new Exception("use the tray to close Spawnline"); f.Close(); return (object)new { closed = f.Text }; });
                case "screenshot":
                    {
                        var (handle, title) = UI(() => { var f = FindForm(q["window"]); return (f.Handle, f.Text); });
                        return new { title, png = Capture(handle) };
                    }
                default: throw new Exception($"unknown call '{path}'");
            }
        }

        // ---------- Auto Rejoin Scripts routes ----------

        [DllImport("user32.dll")] static extern bool IsIconic(IntPtr h);
        [DllImport("user32.dll")] static extern bool IsHungAppWindow(IntPtr h); // true when the window has not answered for 5 s, without waiting

        internal static List<string> Names(string s) => (s ?? "").Split(',').Select(n => n.Trim()).Where(n => n.Length > 0).ToList();

        /// <summary>Every RobloxPlayerBeta with the browser tracker id from its command line (null for clients not started by Spawnline).</summary>
        static List<(int Pid, string Tracker)> Roblox()
        {
            var list = new List<(int, string)>();
            using (var s = new System.Management.ManagementObjectSearcher("SELECT ProcessId, CommandLine FROM Win32_Process WHERE Name='RobloxPlayerBeta.exe'"))
            using (var r = s.Get())
                foreach (var o in r) { var m = Regex.Match(o["CommandLine"]?.ToString() ?? "", Account.TrackerPattern); list.Add((Convert.ToInt32(o["ProcessId"]), m.Success ? m.Groups[1].Value : null)); }
            return list;
        }

        static Dictionary<string, Account> ByTracker() => UI(() => AccountManager.AccountsList.Where(a => !string.IsNullOrEmpty(a.BrowserTrackerID))
            .GroupBy(a => a.BrowserTrackerID).ToDictionary(g => g.Key, g => g.First()));

        static object Clients()
        {
            var accounts = ByTracker();
            var procs = Roblox();
            ClientLogs.Keep(procs.Select(p => p.Pid).ToList());
            var list = new List<object>();
            foreach (var (pid, tracker) in procs)
                try
                {
                    using (var p = Process.GetProcessById(pid))
                    {
                        IntPtr h = p.MainWindowHandle;
                        RECT r = default; if (h != IntPtr.Zero) GetWindowRect(h, out r);
                        var log = ClientLogs.For(pid);
                        Account a = tracker != null && accounts.TryGetValue(tracker, out var x) ? x : null;
                        list.Add(new
                        {
                            pid, account = a?.Username, userId = a?.UserID,
                            placeId = log.Place > 0 ? (long?)log.Place : null, jobId = log.Job, lastDisconnect = log.LastDisconnect, inGame = log.InGame,
                            started = p.StartTime.ToString("HH:mm:ss"), startTime = p.StartTime.ToUniversalTime().ToString("o"),
                            hasWindow = h != IntPtr.Zero, responding = h == IntPtr.Zero ? (bool?)null : !IsHungAppWindow(h),
                            x = r.L, y = r.T, width = r.R - r.L, height = r.B - r.T, minimized = h != IntPtr.Zero && IsIconic(h),
                        });
                    }
                }
                catch { } // exited meanwhile
            return list;
        }

        /// <summary>Place and job/link for "launch": link= is a private server link (…/games/&lt;id&gt;/…?privateServerLinkCode=…) or a roblox.com/share link.</summary>
        /// <summary>saved: each account's saved place/JobID win (Join button behaviour); then place may be empty (main window's Place ID is the fallback).</summary>
        internal static (long Place, string Job) LaunchTarget(string place, string job, string link, bool saved = false)
        {
            place = (place ?? "").Trim(); job = (job ?? "").Trim(); link = (link ?? "").Trim();
            if (link.Length > 0)
            {
                bool shareLink = link.IndexOf("roblox.com/share?", StringComparison.OrdinalIgnoreCase) >= 0;
                if (!shareLink && link.IndexOf("privateServerLinkCode=", StringComparison.OrdinalIgnoreCase) < 0)
                    throw new Exception("link must be a private server link (...privateServerLinkCode=...) or a roblox.com/share link");
                job = link;
                if (place.Length == 0) { var m = Regex.Match(link, @"/games/(\d+)"); if (m.Success) place = m.Groups[1].Value; }
            }
            if (place.Length > 0 && !long.TryParse(place, out _)) throw new Exception($"place must be a number, got '{place}'");
            long.TryParse(place, out long id);
            bool share = job.IndexOf("roblox.com/share?", StringComparison.OrdinalIgnoreCase) >= 0; // carries its own place
            if (id <= 0 && !share && !saved) throw new Exception("place missing: give place=<id>, a link with /games/<id>/, or saved=true");
            return (id, job);
        }

        static object Launch(NameValueCollection q)
        {
            var names = Names(q["accounts"]);
            if (names.Count == 0) throw new Exception("accounts missing");
            bool saved = Saved(q["saved"], q["place"], q["job"], q["link"]);
            var (place, job) = LaunchTarget(q["place"], q["job"], q["link"], saved);
            return UI(() => Main.ControlLaunch(names, place, job, saved));
        }

        /// <summary>saved=true/false, or left out: true when no place, job or link is given.</summary>
        internal static bool Saved(string saved, string place, string job, string link)
        {
            switch ((saved ?? "").Trim().ToLowerInvariant())
            {
                case "": return string.IsNullOrWhiteSpace(place) && string.IsNullOrWhiteSpace(job) && string.IsNullOrWhiteSpace(link);
                case "true": case "1": return true;
                case "false": case "0": return false;
                default: throw new Exception($"saved must be true or false, got '{saved}'");
            }
        }

        static object Kill(NameValueCollection q)
        {
            var procs = Roblox();
            var pids = new List<int>(); var missing = new List<string>();
            if (!string.IsNullOrEmpty(q["pid"]))
            {
                if (!int.TryParse(q["pid"], out int pid)) throw new Exception("pid must be a number");
                if (!procs.Any(p => p.Pid == pid)) throw new Exception($"{pid} is not a running Roblox client"); // never close other programs
                pids.Add(pid);
            }
            else
            {
                var names = Names(q["accounts"]);
                if (names.Count == 0) throw new Exception("accounts or pid missing");
                var trackers = UI(() =>
                {
                    missing.AddRange(names.Where(n => !AccountManager.AccountsList.Any(a => string.Equals(a.Username, n, StringComparison.OrdinalIgnoreCase))));
                    return AccountManager.AccountsList.Where(a => names.Any(n => string.Equals(a.Username, n, StringComparison.OrdinalIgnoreCase))).Select(a => a.BrowserTrackerID).Where(t => !string.IsNullOrEmpty(t)).ToList();
                });
                pids.AddRange(procs.Where(p => p.Tracker != null && trackers.Contains(p.Tracker)).Select(p => p.Pid));
            }
            var killed = new List<int>();
            foreach (int pid in pids) try { using (var p = Process.GetProcessById(pid)) { p.Kill(); killed.Add(pid); } } catch { } // exit code 0xFFFFFFFF: built-in auto rejoin leaves it alone
            if (killed.Count > 0) Program.Logger.Info("Script closed Roblox client(s): " + string.Join(", ", killed));
            return new { killed, missing };
        }

        static object Notify(string text)
        {
            text = (text ?? "").Trim();
            if (text.Length == 0) throw new Exception("text missing");
            if (text.Length > 300) text = text.Substring(0, 300);
            Program.Logger.Info("Script: " + text);
            Main.BeginInvoke((Action)(() => Main.ShowToast(text)));
            return new { shown = text };
        }

        static string Clean(string t) => (t ?? "").Replace("&", "").Trim();
        static IEnumerable<ToolStripItem> Items(ToolStripItemCollection c) { foreach (ToolStripItem i in c) { yield return i; if (i is ToolStripDropDownItem d) foreach (var x in Items(d.DropDownItems)) yield return x; } }

        [DllImport("user32.dll")] static extern bool PrintWindow(IntPtr h, IntPtr dc, uint flags);
        [DllImport("user32.dll")] static extern bool GetWindowRect(IntPtr h, out RECT r);
        struct RECT { public int L, T, R, B; }
        [DllImport("dwmapi.dll")] static extern int DwmGetWindowAttribute(IntPtr h, int attr, out RECT r, int size);

        // PrintWindow works for covered or off-screen windows, so nothing on the user's screen moves.
        static string Capture(IntPtr handle)
        {
            GetWindowRect(handle, out var r);
            using (var bmp = new Bitmap(Math.Max(1, r.R - r.L), Math.Max(1, r.B - r.T)))
            {
                using (var g = Graphics.FromImage(bmp)) { var dc = g.GetHdc(); PrintWindow(handle, dc, 2); g.ReleaseHdc(dc); }
                // the window rect includes Windows' invisible resize border (prints black): keep only the visible frame
                var crop = new Rectangle(0, 0, bmp.Width, bmp.Height);
                if (DwmGetWindowAttribute(handle, 9, out RECT f, Marshal.SizeOf(typeof(RECT))) == 0)
                    crop = Rectangle.Intersect(crop, new Rectangle(f.L - r.L, f.T - r.T, f.R - f.L, f.B - f.T));
                using (var cut = bmp.Clone(crop, bmp.PixelFormat))
                using (var ms = new MemoryStream()) { cut.Save(ms, ImageFormat.Png); return Convert.ToBase64String(ms.ToArray()); }
            }
        }
    }
}
