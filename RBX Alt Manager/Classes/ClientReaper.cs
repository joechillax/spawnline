using Microsoft.Win32.SafeHandles;
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;

namespace RBX_Alt_Manager.Classes
{
    internal static class ClientReaper
    {
        // A PID alone can be recycled during a batch launch.
        internal sealed class Watch
        {
            internal long Birth;
            internal uint Thread;
            internal DateTime SeenUtc;
            double? missing;
            double lastSample;
            internal double NextLogCheck;

            internal bool Due(long birth, uint visibleThread, bool protectedWindow, double now, DateTime utc)
            {
                if (Birth != birth) { Birth = birth; Thread = 0; missing = null; }
                if (visibleThread != 0) { NextLogCheck = 0; Thread = visibleThread; SeenUtc = utc; }
                if (Thread == 0 || visibleThread != 0 || protectedWindow)
                {
                    missing = null;
                    return false;
                }
                // Do not count time asleep or time spent unable to inspect the desktop.
                if (!missing.HasValue || now - lastSample > 12) missing = now;
                lastSample = now;
                return now - missing.Value >= 15;
            }
        }

        sealed class Windows
        {
            internal uint Visible, Hidden;
            internal bool Protect;
        }

        static readonly Dictionary<int, Watch> Watches = new Dictionary<int, Watch>();
        static readonly Stopwatch Clock = Stopwatch.StartNew();

        static bool Inspect(Dictionary<int, Windows> targets)
        {
            return EnumWindows((h, l) =>
            {
                uint tid = GetWindowThreadProcessId(h, out uint pid);
                if (!targets.TryGetValue((int)pid, out var w)) return true;
                var name = new StringBuilder(128);
                if (GetClassName(h, name, name.Capacity) == 0) w.Protect = true;
                else if (name.ToString() == "WINDOWSCLIENT")
                {
                    if (IsWindowVisible(h) || IsIconic(h)) w.Visible = tid;
                    else if (w.Hidden != 0 && w.Hidden != tid) w.Protect = true;
                    else w.Hidden = tid;
                }
                else if (IsWindowVisible(h)) w.Protect = true;
                return true;
            }, IntPtr.Zero);
        }

        // Only trust the window thread's own application shutdown. Leaving a server,
        // teleporting, disconnecting or hiding a window is insufficient.
        static readonly Regex Shutdown = new Regex(@"^([^,]+),[0-9.]+,([0-9a-fA-F]+),[0-9]+(?:,[A-Za-z]+)? \[FLog::SingleSurfaceApp\] shutDown:");
        internal static bool Confirmed(string tail, uint thread, DateTime seen)
        {
            bool closing = false;
            foreach (string line in tail.Split('\n'))
            {
                if (line.Contains("! Joining game") || line.Contains("joinUGCGame")) closing = false;
                var m = Shutdown.Match(line);
                if (m.Success)
                    closing = uint.TryParse(m.Groups[2].Value, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var tid)
                        && tid == thread && DateTime.TryParse(m.Groups[1].Value, CultureInfo.InvariantCulture,
                            DateTimeStyles.AdjustToUniversal | DateTimeStyles.AssumeUniversal, out var time) && time >= seen;
            }
            return closing;
        }

        static bool ShutdownLogged(Watch watch)
        {
            if (Clock.Elapsed.TotalSeconds < watch.NextLogCheck) return false;
            watch.NextLogCheck = Clock.Elapsed.TotalSeconds + 30;
            var dir = new DirectoryInfo(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Roblox", "logs"));
            if (!dir.Exists) return false;
            foreach (var f in dir.EnumerateFiles("*_Player_*_last.log"))
            {
                if (f.LastWriteTimeUtc < watch.SeenUtc || f.Name.Contains("CrashHandler")) continue;
                using (var stream = new FileStream(f.FullName, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
                {
                    stream.Position = Math.Max(0, stream.Length - 65536);
                    using (var reader = new StreamReader(stream))
                        if (Confirmed(reader.ReadToEnd(), watch.Thread, watch.SeenUtc)) return true;
                }
            }
            return false;
        }

        internal static bool CanClose(uint visible, uint hidden, bool protect, uint thread, Func<bool> shutdown)
            => !protect && visible == 0 && thread != 0 && (hidden == 0 || (hidden == thread && shutdown()));

        static void Finish(int pid, Watch watch)
        {
            // Query creation time and end the process through the same handle, even if its PID is reused.
            using (var handle = OpenProcess(0x1000 | 1, false, pid))
            {
                if (handle.IsInvalid || !GetProcessTimes(handle, out long birth, out _, out _, out _) || birth != watch.Birth) return;
                var w = new Windows();
                var target = new Dictionary<int, Windows> { [pid] = w };
                if (!Inspect(target) || !CanClose(w.Visible, w.Hidden, w.Protect, watch.Thread, () => ShutdownLogged(watch))) return;
                var final = new Windows();
                target[pid] = final;
                if (!Inspect(target) || final.Protect || final.Visible != 0 || final.Hidden != w.Hidden) return;
                if (TerminateProcess(handle, uint.MaxValue))
                {
                    Watches.Remove(pid);
                    Program.Logger.Info($"Closed leftover Roblox process {pid} after its game window closed.");
                }
                else Program.Logger.Warn($"Cleanup could not close Roblox process {pid}.");
            }
        }

        // Publish completed scans only. The faster Alt Saver timer never enumerates windows.
        static volatile Dictionary<int, long> warmed = new Dictionary<int, long>();
        internal static bool PastStartup(Process p)
        {
            if (!warmed.TryGetValue(p.Id, out long birth)) return false;
            try { return p.StartTime.ToFileTimeUtc() == birth; }
            catch { return false; }
        }

        internal static bool Eligible(double age, uint visible, bool previouslyVisible)
            => age >= 30 && visible != 0 && previouslyVisible;

        static HashSet<long> lastVisible = new HashSet<long>();
        public static HashSet<int> Check()
        {
            var ready = new Dictionary<int, long>();
            var visible = new HashSet<int>();
            var births = new HashSet<long>();
            var snapshot = DateTime.UtcNow;
            var players = Process.GetProcessesByName("RobloxPlayerBeta");
            try
            {
                var windows = players.ToDictionary(p => p.Id, p => new Windows());
                foreach (int id in Watches.Keys.Where(id => !windows.ContainsKey(id)).ToArray()) Watches.Remove(id);
                if (!Inspect(windows)) { Watches.Clear(); warmed = ready; lastVisible.Clear(); return visible; }
                int session;
                using (var self = Process.GetCurrentProcess()) session = self.SessionId;
                foreach (var p in players)
                {
                    try
                    {
                        if (p.SessionId != session || p.HasExited || p.StartTime.ToUniversalTime() > snapshot) continue;
                        if (!Watches.TryGetValue(p.Id, out var watch)) Watches[p.Id] = watch = new Watch();
                        var w = windows[p.Id];
                        var start = p.StartTime.ToUniversalTime();
                        var birth = start.ToFileTimeUtc();
                        if (w.Visible != 0) { visible.Add(p.Id); births.Add(birth); }
                        if (Eligible((snapshot - start).TotalSeconds, w.Visible, lastVisible.Contains(birth))) ready[p.Id] = birth;
                        if (watch.Due(birth, w.Visible, w.Protect, Clock.Elapsed.TotalSeconds, snapshot))
                            Finish(p.Id, watch);
                    }
                    catch (Exception x)
                    {
                        Watches.Remove(p.Id);
                        Program.Logger.Warn($"Skipped Roblox cleanup for {p.Id}: {x.GetType().Name}");
                    }
                }
            }
            finally { foreach (var p in players) p.Dispose(); }
            lastVisible = births;
            warmed = ready;
            return visible;
        }

        delegate bool EnumProc(IntPtr h, IntPtr l);
        [DllImport("user32.dll")] static extern bool EnumWindows(EnumProc cb, IntPtr l);
        [DllImport("user32.dll")] static extern bool IsWindowVisible(IntPtr h);
        [DllImport("user32.dll")] static extern bool IsIconic(IntPtr h);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern int GetClassName(IntPtr h, StringBuilder s, int n);
        [DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(IntPtr h, out uint pid);
        [DllImport("kernel32.dll")] static extern SafeProcessHandle OpenProcess(int access, bool inherit, int pid);
        [DllImport("kernel32.dll")] static extern bool GetProcessTimes(SafeProcessHandle h, out long birth, out long exit, out long kernel, out long user);
        [DllImport("kernel32.dll")] static extern bool TerminateProcess(SafeProcessHandle h, uint code);
    }
}
