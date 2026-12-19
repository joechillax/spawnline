using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;

namespace RBX_Alt_Manager.Classes
{
    /// <summary>What a Roblox client's own log says (for the script API "clients" route): the game it joined and its last disconnect or kick line.
    /// Reads only the new part of each log on every call. Nothing is sent to or read from the Roblox process itself.</summary>
    internal static class ClientLogs
    {
        internal class State { public string Log; public long Pos; public long Place; public string Job; public string LastDisconnect; public bool? InGame; }

        static readonly Dictionary<int, State> States = new Dictionary<int, State>();
        static readonly Regex Joining = new Regex(@"! Joining game '([\w\-]{36})' place (\d+)");
        static readonly Regex Lost = new Regex(@"Sending disconnect with reason|Lost connection with reason|Disconnection Notification|kicked from this experience|\(Error Code: \d+\)", RegexOptions.IgnoreCase);
        static readonly Regex Left = new Regex(@"\[FLog::SingleSurfaceApp\] leaveUGCGameInternal"); // the new Roblox app goes back to its home screen; the process keeps running
        internal const string LeftText = "Left the game (back on the Roblox home screen)";
        static readonly Regex Prefix = new Regex(@"^\S+,[\d.]+,[0-9a-f]+,\d+\s+"); // "2026-12-18T10:00:00.000Z,12.3,1a2b,6 "

        /// <summary>One log line: a join resets the disconnect (also after a teleport), a disconnect or kick line is kept without its time prefix.</summary>
        internal static void Feed(State s, string line)
        {
            var j = Joining.Match(line);
            if (j.Success) { s.Job = j.Groups[1].Value; s.Place = long.Parse(j.Groups[2].Value); s.LastDisconnect = null; s.InGame = true; }
            else if (Left.IsMatch(line)) { s.InGame = false; s.LastDisconnect = LeftText; } // a teleport logs no leave line
            else if (Lost.IsMatch(line)) s.LastDisconnect = Prefix.Replace(line.Trim(), "");
        }

        public static State For(int pid)
        {
            lock (States)
            {
                if (!States.TryGetValue(pid, out var s))
                {
                    string log = AutoRejoin.FindLog(pid);
                    if (log == null) return new State();
                    States[pid] = s = new State { Log = log };
                }
                try
                {
                    using (var fs = new FileStream(s.Log, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
                    {
                        if (fs.Length > s.Pos)
                        {
                            fs.Seek(s.Pos, SeekOrigin.Begin);
                            var bytes = new byte[fs.Length - s.Pos];
                            int n = fs.Read(bytes, 0, bytes.Length);
                            int end = Array.LastIndexOf(bytes, (byte)'\n', Math.Max(0, n - 1));
                            if (n > 0 && end >= 0) // a half-written last line is read whole next time
                            {
                                s.Pos += end + 1;
                                foreach (var line in Encoding.UTF8.GetString(bytes, 0, end).Split('\n')) Feed(s, line);
                            }
                        }
                    }
                }
                catch { } // log rotated or locked: keep what we know
                return s;
            }
        }

        /// <summary>Forget clients that are gone.</summary>
        public static void Keep(ICollection<int> live) { lock (States) foreach (var pid in new List<int>(States.Keys)) if (!live.Contains(pid)) States.Remove(pid); }
    }
}
