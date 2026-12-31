using System;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;

namespace RBX_Alt_Manager.Classes
{
    // Only for a newly launched player. Never activate it over the user's current game.
    internal sealed class LaunchWindow
    {
        readonly Stopwatch elapsed = Stopwatch.StartNew();
        IntPtr candidate;
        long foundAt;
        bool requested, logged;

        internal bool Poll(int pid, bool allowShow)
        {
            IntPtr game = IntPtr.Zero;
            EnumWindows((h, _) =>
            {
                GetWindowThreadProcessId(h, out uint owner);
                if (owner != pid || GetWindow(h, 4) != IntPtr.Zero) return true; // GW_OWNER
                var name = new StringBuilder(64);
                if (GetClassName(h, name, name.Capacity) == 0 || name.ToString() != "WINDOWSCLIENT") return true;
                game = h;
                return !IsWindowVisible(h);
            }, IntPtr.Zero);
            if (game == IntPtr.Zero) { candidate = IntPtr.Zero; return false; }
            if (candidate != game)
            {
                candidate = game;
                foundAt = elapsed.ElapsedMilliseconds;
                requested = logged = false;
            }
            if (IsIconic(game)) return true; // respect a manual minimize
            if (!GetClientRect(game, out var rect) || rect.Right < 100 || rect.Bottom < 80) return false;
            if (!IsWindowVisible(game))
            {
                if (allowShow && !requested && elapsed.ElapsedMilliseconds - foundAt >= 250)
                {
                    GetWindowThreadProcessId(game, out uint owner);
                    if (owner == pid && !IsIconic(game) && !IsWindowVisible(game))
                    {
                        requested = true;
                        ShowWindowAsync(game, 4); // SW_SHOWNOACTIVATE
                    }
                }
                return false;
            }
            if (!logged)
            {
                logged = true;
                Program.Logger.Info($"Roblox {pid}: game window found at {foundAt} ms, visible at {elapsed.ElapsedMilliseconds} ms, early show requested: {requested}.");
            }
            // A splash or an unresponsive game should not release the next queued launch.
            return SendMessageTimeout(game, 0, IntPtr.Zero, IntPtr.Zero, 2, 75, out _) != IntPtr.Zero;
        }

        delegate bool EnumProc(IntPtr h, IntPtr l);
        [StructLayout(LayoutKind.Sequential)] struct Rect { public int Left, Top, Right, Bottom; }
        [DllImport("user32.dll")] static extern bool EnumWindows(EnumProc callback, IntPtr param);
        [DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(IntPtr h, out uint pid);
        [DllImport("user32.dll")] static extern IntPtr GetWindow(IntPtr h, uint cmd);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern int GetClassName(IntPtr h, StringBuilder s, int count);
        [DllImport("user32.dll")] static extern bool GetClientRect(IntPtr h, out Rect rect);
        [DllImport("user32.dll")] static extern bool IsWindowVisible(IntPtr h);
        [DllImport("user32.dll")] static extern bool IsIconic(IntPtr h);
        [DllImport("user32.dll")] static extern bool ShowWindowAsync(IntPtr h, int cmd);
        [DllImport("user32.dll")] static extern IntPtr SendMessageTimeout(IntPtr h, uint msg, IntPtr w, IntPtr l, uint flags, uint timeout, out IntPtr result);
    }
}
