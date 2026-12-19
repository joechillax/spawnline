using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;

namespace RBX_Alt_Manager.Classes
{
    /// <summary>Rejoins the same game when a client's Roblox log shows it disconnected for 30 s, or when it crashes.</summary>
    internal static class AutoRejoin
    {
        class Client { public string Log, Tracker; public long Pos, Place; public DateTime? Lost; public bool Alerted; public Microsoft.Win32.SafeHandles.SafeProcessHandle H; } // H: query + wait rights only, kept open so the exit code stays readable

        static readonly Dictionary<int, Client> Clients = new Dictionary<int, Client>();
        static readonly Dictionary<string, List<DateTime>> Tries = new Dictionary<string, List<DateTime>>();
        static readonly string Logs = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Roblox", "logs");
        static readonly Regex Joining = new Regex(@"! Joining game '[\w\-]{36}' place (\d+)");
        static readonly Regex Disconnect = new Regex(@"\[FLog::Network\] Sending disconnect with reason");
        static readonly Regex Stamp = new Regex(@"_(\d{8}T\d{6}Z)_Player_");
        const int GraceSeconds = 30, CooldownSeconds = 90, MaxTries = 3, TriesWindowMinutes = 10; // 30 s: a slow teleport has time to log its new join

        public static bool On => AccountManager.General.Exists("AutoRejoin") && AccountManager.General.Get<bool>("AutoRejoin");

        // Windows error codes (0xC0000005 access violation, ...) mean a crash. 0 = window closed, 1 = Task Manager,
        // 0xFFFFFFFF = ended by Spawnline itself (Process.Kill): none of those rejoin.
        static bool Crashed(uint code) => code >= 0x80000000 && code != 0xFFFFFFFF;

        /// <summary>Called from the 5 s client scan (background thread) with every (tracker id, process id) pair.</summary>
        public static void Check(List<KeyValuePair<string, int>> clients)
        {
            var live = new HashSet<int>(clients.Select(c => c.Value));

            // clients that are gone: rejoin only after a crash, and only if the account has no other client open
            foreach (var gone in Clients.Where(c => !live.Contains(c.Key)).ToList())
            {
                Clients.Remove(gone.Key);
                var c = gone.Value;
                uint? code = LimitedHandle.ExitCode(c.H);
                if (code == null || !Crashed(code.Value) || clients.Any(x => x.Key == c.Tracker)) continue;
                string why = $"crashed (exit code 0x{code.Value:X8})";
                bool rejoining = On && c.Place > 0 && Rejoin(c.Tracker, c.Place, why, 0);
                Alerts.Send($"{Name(c.Tracker)} {why}." + (rejoining ? " Rejoining." : ""));
            }
            if (!(On || Alerts.On) || !Directory.Exists(Logs)) return;

            foreach (var t in clients)
            {
                if (!Clients.TryGetValue(t.Value, out var c))
                {
                    string log = FindLog(t.Value); if (log == null) continue;
                    var h = LimitedHandle.Open(t.Value, LimitedHandle.QueryLimited | LimitedHandle.Synchronize); if (h == null) continue; // holding the handle keeps the exit code readable
                    Clients[t.Value] = c = new Client { Log = log, Tracker = t.Key, H = h };
                }
                Read(c);
                if (c.Lost == null || c.Place <= 0 || (DateTime.UtcNow - c.Lost.Value).TotalSeconds < GraceSeconds) continue;
                if (clients.Any(x => x.Key == t.Key && x.Value != t.Value)) continue; // the account was joined somewhere else: that client is the one to keep
                bool rejoining = On && Rejoin(t.Key, c.Place, "was disconnected", t.Value);
                if (!c.Alerted) { c.Alerted = true; Alerts.Send($"{Name(t.Key)} was disconnected." + (rejoining ? " Rejoining." : "")); }
                if (rejoining) Clients.Remove(t.Value);
            }
        }

        static bool Rejoin(string tracker, long place, string why, int killPid)
        {
            var tries = Tries.TryGetValue(tracker, out var t) ? t : Tries[tracker] = new List<DateTime>();
            tries.RemoveAll(x => (DateTime.UtcNow - x).TotalMinutes > TriesWindowMinutes);
            if (tries.Count > 0 && (DateTime.UtcNow - tries.Last()).TotalSeconds < CooldownSeconds) return false;
            Account account;
            try { account = AccountManager.AccountsList?.ToArray().FirstOrDefault(a => a.BrowserTrackerID == tracker); } catch { return false; } // list changed under us: next scan
            if (account == null) return false;
            if (tries.Count >= MaxTries) { if (tries.Count == MaxTries) { Program.Logger.Warn($"Auto rejoin: {account.Username} failed {MaxTries} times in {TriesWindowMinutes} minutes, giving up for now."); Alerts.Send($"Auto rejoin gave up on {account.Username}: {MaxTries} tries in {TriesWindowMinutes} minutes."); tries.Add(DateTime.UtcNow); } return false; }
            tries.Add(DateTime.UtcNow);
            if (killPid > 0) try { Process.GetProcessById(killPid).Kill(); } catch { }
            Program.Logger.Info($"Auto rejoin: {account.Username} {why}, joining place {place} again.");
            AccountManager.Instance?.BeginInvoke((Action)(async () =>
            {
                string res;
                try { await System.Threading.Tasks.Task.Delay(3000); res = await account.JoinServer(place); }
                catch (Exception x) { res = x.Message; }
                if (res == null || !res.Contains("Success")) { Program.Logger.Error($"Auto rejoin of {account.Username} failed: {res}"); Alerts.Send($"Rejoin of {account.Username} failed: {res}"); }
            }));
            return true;
        }

        static string Name(string tracker)
        {
            try { return AccountManager.AccountsList?.ToArray().FirstOrDefault(a => a.BrowserTrackerID == tracker)?.Username ?? "An account"; } catch { return "An account"; }
        }

        // Roblox names each log after the time its client started (UTC)
        internal static string FindLog(int pid)
        {
            try
            {
                var start = Process.GetProcessById(pid).StartTime.ToUniversalTime();
                return new DirectoryInfo(Logs).GetFiles("*_Player_*_last.log").Where(f => f.Name.IndexOf("CrashHandler", StringComparison.OrdinalIgnoreCase) < 0)
                    .Select(f => (f, m: Stamp.Match(f.Name)))
                    .Where(x => x.m.Success && DateTime.TryParseExact(x.m.Groups[1].Value, "yyyyMMdd'T'HHmmss'Z'", CultureInfo.InvariantCulture, DateTimeStyles.AdjustToUniversal | DateTimeStyles.AssumeUniversal, out _))
                    .Select(x => (x.f, d: Math.Abs((DateTime.ParseExact(x.m.Groups[1].Value, "yyyyMMdd'T'HHmmss'Z'", CultureInfo.InvariantCulture, DateTimeStyles.AdjustToUniversal | DateTimeStyles.AssumeUniversal) - start).TotalSeconds)))
                    .Where(x => x.d < 20).OrderBy(x => x.d).Select(x => x.f.FullName).FirstOrDefault();
            }
            catch { return null; }
        }

        static void Read(Client c)
        {
            try
            {
                using (var fs = new FileStream(c.Log, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
                {
                    if (fs.Length <= c.Pos) return;
                    fs.Seek(c.Pos, SeekOrigin.Begin);
                    var bytes = new byte[fs.Length - c.Pos];
                    int n = fs.Read(bytes, 0, bytes.Length);
                    int end = Array.LastIndexOf(bytes, (byte)'\n', Math.Max(0, n - 1));
                    if (n == 0 || end < 0) return; // only part of a line so far: read it whole next time
                    c.Pos += end + 1;
                    foreach (var line in Encoding.UTF8.GetString(bytes, 0, end).Split('\n'))
                    {
                        var j = Joining.Match(line);
                        if (j.Success) { c.Place = long.Parse(j.Groups[1].Value); c.Lost = null; } // also clears a teleport's short disconnect
                        else if (Disconnect.IsMatch(line)) c.Lost = c.Lost ?? DateTime.UtcNow;
                    }
                }
            }
            catch { }
        }
    }
}
