#if !ISOLATED_REAPER_TEST
#error Use ClientReaperTests.ps1 to build against isolated processes.
#endif
using System;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows.Forms;
using R = RBX_Alt_Manager.Classes.ClientReaper;

// Compile in isolation with a unique test process name and a private log directory.
// Never point this fixture at actual Roblox processes.
class Program
{
    public static class Logger
    {
        public static void Info(string text) => Console.WriteLine(text);
        public static void Warn(string text) => Console.WriteLine(text);
    }
    static void Assert(bool ok, string message)
    {
        if (!ok) throw new Exception(message);
        Console.WriteLine("PASS " + message);
    }
    static void Main(string[] args)
    {
        var exe = Application.ExecutablePath;
        if (!Path.GetFileName(exe).StartsWith("SLTest")) throw new Exception("Test exe only");
        if (args.Length != 0) { Simulate(args[0]); return; }
        var watch = new R.Watch();
        var now = DateTime.UtcNow;
        watch.Due(1, 123, false, 0, now);
        watch.Due(1, 0, false, 5, now);
        Assert(!watch.Due(1, 0, false, 15, now), "grace period");
        Assert(!watch.Due(2, 0, false, 20, now), "recycled PID");
        watch.Due(2, 123, false, 25, now);
        watch.Due(2, 0, false, 30, now);
        Assert(!watch.Due(2, 0, false, 70, now), "suspended timer");
        Assert(!R.CanClose(0, 123, false, 456, () => true), "different thread");
        Assert(!R.CanClose(0, 0, true, 123, () => true), "other visible window");
        var line = Entry(123);
        Assert(!R.Confirmed(line, 456, now), "another player's shutdown");
        Assert(!R.Confirmed(line, 123, now.AddMinutes(1)), "old shutdown");
        Assert(!R.Confirmed(line + "\n! Joining game", 123, now), "new join");
        Assert(!R.Confirmed("[FLog::SingleSurfaceApp] leaveUGCGameInternal", 123, now), "leave alone");
        string[] modes = { "destroy", "closing", "active", "minimized", "hidden", "reopen", "startup" };
        var clients = Array.ConvertAll(modes, m => Process.Start(new ProcessStartInfo(exe, m) {
            UseShellExecute = false, CreateNoWindow = true }));
        for (int i = 0; i < 25; i++)
        {
            Thread.Sleep(1000);
            R.Check();
            if (i == 12) foreach (var p in clients) Assert(!p.HasExited, "still alive during grace");
        }
        for (int i = 0; i < modes.Length; i++)
            Assert(i < 2 ? clients[i].HasExited && clients[i].ExitCode == -1 : !clients[i].HasExited, modes[i]);
    }

    static string Entry(uint tid) => DateTime.UtcNow.ToString("O") + ",1.22," + tid.ToString("x") +
        ",6 [FLog::SingleSurfaceApp] shutDown: (stage:UGCGame).";

    static void Simulate(string mode)
    {
        var wc = new WClass { name = "WINDOWSCLIENT", proc = DefWindowProc };
        if (RegisterClass(ref wc) == 0) throw new Exception("window class");
        var h = CreateWindowEx(0x80, wc.name, "Spawnline test", unchecked((int)0x80000000), -5000, -5000,
            10, 10, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero);
        if (h == IntPtr.Zero) throw new Exception("window");
        if (mode != "startup") ShowWindow(h, mode == "minimized" ? 7 : 4);
        for (int i = 0; i < 300; i++)
        {
            Application.DoEvents();
            Thread.Sleep(100);
            if (i == 39)
            {
                if (mode == "destroy") DestroyWindow(h);
                if (mode == "closing" || mode == "hidden" || mode == "reopen") ShowWindow(h, 0);
                if (mode == "closing")
                {
                    var dir = Directory.CreateDirectory(Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "Roblox", "logs"));
                    File.WriteAllText(Path.Combine(dir.FullName, Guid.NewGuid() + "_Player_test_last.log"), Entry(GetCurrentThreadId()));
                }
            }
            if (i == 110 && mode == "reopen") ShowWindow(h, 4);
        }
        GC.KeepAlive(wc.proc);
    }
    delegate IntPtr Proc(IntPtr h, uint m, IntPtr w, IntPtr l);
    [StructLayout(LayoutKind.Sequential, CharSet=CharSet.Unicode)]
    struct WClass { public uint style; public Proc proc; public int c, w; public IntPtr instance, icon, cursor, bg; public string menu, name; }
    [DllImport("user32.dll", CharSet=CharSet.Unicode)] static extern ushort RegisterClass(ref WClass wc);
    [DllImport("user32.dll", CharSet=CharSet.Unicode)] static extern IntPtr DefWindowProc(IntPtr h, uint m, IntPtr w, IntPtr l);
    [DllImport("user32.dll", CharSet=CharSet.Unicode)] static extern IntPtr CreateWindowEx(int ex, string cl, string title, int style, int x, int y, int width, int height, IntPtr parent, IntPtr menu, IntPtr instance, IntPtr param);
    [DllImport("user32.dll")] static extern bool DestroyWindow(IntPtr h);
    [DllImport("user32.dll")] static extern bool ShowWindow(IntPtr h, int mode);
    [DllImport("kernel32.dll")] static extern uint GetCurrentThreadId();
}
