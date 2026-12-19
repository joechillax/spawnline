using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Runtime.InteropServices;

namespace RBX_Alt_Manager.Classes
{
    /// <summary>Ends Roblox clients whose game window closed but whose process kept running; clients still starting are skipped.</summary>
    internal static class ClientReaper
    {
        static readonly HashSet<int> HadWindow = new HashSet<int>();
        static readonly Dictionary<int, int> Missed = new Dictionary<int, int>();
        const int Checks = 2; // called every 5 s: about 10 s without a window

        public static void Check()
        {
            var procs = Process.GetProcessesByName("RobloxPlayerBeta");
            var withWindow = new HashSet<int>();
            EnumWindows((h, l) =>
            {
                var c = new System.Text.StringBuilder(32);
                if (GetClassName(h, c, c.Capacity) > 0 && c.ToString() == "WINDOWSCLIENT") { GetWindowThreadProcessId(h, out uint pid); withWindow.Add((int)pid); }
                return true;
            }, IntPtr.Zero);

            var alive = new HashSet<int>(procs.Select(p => p.Id));
            HadWindow.RemoveWhere(id => !alive.Contains(id));
            foreach (var id in Missed.Keys.Where(id => !alive.Contains(id)).ToList()) Missed.Remove(id);

            foreach (var p in procs)
            {
                if (withWindow.Contains(p.Id)) { HadWindow.Add(p.Id); Missed.Remove(p.Id); continue; }
                if (!HadWindow.Contains(p.Id)) continue; // still starting
                Missed[p.Id] = Missed.TryGetValue(p.Id, out int n) ? n + 1 : 1;
                if (Missed[p.Id] < Checks) continue;
                try { p.Kill(); Program.Logger.Info($"Ended Roblox process {p.Id}: its window was closed but it kept running."); } catch (Exception x) { Program.Logger.Warn($"Could not end Roblox process {p.Id}: {x.Message}"); }
                HadWindow.Remove(p.Id); Missed.Remove(p.Id);
            }
        }

        delegate bool EnumProc(IntPtr h, IntPtr l);
        [DllImport("user32.dll")] static extern bool EnumWindows(EnumProc cb, IntPtr l);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern int GetClassName(IntPtr h, System.Text.StringBuilder s, int n);
        [DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(IntPtr h, out uint pid);
    }
}
