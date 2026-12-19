using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace RBX_Alt_Manager.Classes
{
    /// <summary>Auto Rejoin Scripts (setting RejoinScripts, off by default): runs the user's own Python scripts from &lt;Spawnline&gt;\rejoin-scripts.
    /// Each script is a child process in its own Windows job object, so stopping it or closing (or crashing) Spawnline ends it and anything it started.
    /// Scripts get SPAWNLINE_PORT and SPAWNLINE_TOKEN and talk to ControlServer; they never get passwords or cookies.</summary>
    internal static class RejoinScripts
    {
        public enum State { Off, Running, Stopped, Crashed }

        public class Script
        {
            public string Name, File;
            public State Status = State.Off;
            public int Pid, ExitCode;
            public DateTime Started;
            public readonly List<string> Log = new List<string>();
            public long Total; // lines ever added (Log keeps the last 500)
            internal Process Proc;
            internal IntPtr Job;
            internal bool StopAsked;
            internal readonly List<DateTime> Restarts = new List<DateTime>();
            public string LastLine { get { lock (Log) return Log.Count > 0 ? Log[Log.Count - 1] : ""; } }
        }

        public const string Helper = "spawnline.py"; // the API wrapper, not a script to run
        const int LogLines = 500;
        public static string Folder => Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "rejoin-scripts");
        public static event Action<Script> Changed; // any thread

        static readonly Dictionary<string, Script> Scripts = new Dictionary<string, Script>(StringComparer.OrdinalIgnoreCase);
        static bool Hooked;

        static bool Flag(string key, bool fallback) => AccountManager.General.Exists(key) ? AccountManager.General.Get<bool>(key) : fallback;
        public static bool On => Flag("RejoinScripts", false);
        public static bool AutoStart => Flag("RejoinAutoStart", true);
        public static bool RestartCrashed => Flag("RejoinRestart", true);
        public static int MaxRestartsPerHour => AccountManager.General.Exists("RejoinMaxRestarts") ? Math.Max(0, AccountManager.General.Get<int>("RejoinMaxRestarts")) : 5;

        static HashSet<string> EnabledSet() => new HashSet<string>(ControlServer.Names(AccountManager.General.Exists("RejoinScriptsOn") ? AccountManager.General.Get<string>("RejoinScriptsOn") : ""), StringComparer.OrdinalIgnoreCase);
        public static bool IsEnabled(string name) => EnabledSet().Contains(name);

        /// <summary>At Spawnline start: put the bundled files in place and start the enabled scripts.</summary>
        public static void Start()
        {
            if (!Hooked) { Hooked = true; Application.ApplicationExit += (s, e) => StopAll(); }
            if (On || Directory.Exists(Folder)) // keep spawnline.py and README current after an update, also while switched off
                try { WriteBundledFiles(); } catch (Exception x) { Program.Logger.Warn("Rejoin scripts folder: " + x.Message); }
            if (!On) return;
            if (AutoStart) foreach (var s in List()) if (IsEnabled(s.Name)) Run(s.Name);
        }

        public static event Action MasterChanged; // UI thread

        /// <summary>The one Auto Rejoin switch (main window and Settings): off stops every script, on starts the enabled ones again.
        /// Remembered in RejoinScripts (default off). Returns false when the user declines the first-time warning.</summary>
        public static bool SetMaster(bool on)
        {
            if (on == On) return true;
            if (on && !Flag("RejoinScriptsWarned", false))
            {
                if (MessageBox.Show("Auto Rejoin runs your own Python scripts from the rejoin-scripts folder next to Spawnline.exe.\n\n" +
                        "\u2022 They can list your accounts and Roblox clients, launch saved accounts and close Roblox clients\n" +
                        "\u2022 They never get your passwords or cookies, and nothing is injected into Roblox\n" +
                        "\u2022 This turns on Spawnline's local API (localhost only, with a token file). Any program that can read that file can use it too\n\n" +
                        "Only run scripts you wrote or read yourself. Continue?", "Auto Rejoin", MessageBoxButtons.YesNo, MessageBoxIcon.Warning) != DialogResult.Yes) return false;
                AccountManager.General.Set("RejoinScriptsWarned", "true");
            }
            AccountManager.General.Set("RejoinScripts", on ? "true" : "false");
            AccountManager.IniSettings.Save("SpawnlineSettings.ini");
            Program.Logger.Info("Auto Rejoin " + (on ? "on" : "off"));
            FeatureChanged();
            MasterChanged?.Invoke();
            return true;
        }

        /// <summary>Master switch changed: API on/off, scripts started or stopped.</summary>
        static void FeatureChanged()
        {
            ControlServer.Sync();
            if (On) { try { WriteBundledFiles(); } catch (Exception x) { Program.Logger.Warn("Rejoin scripts folder: " + x.Message); } foreach (var s in List()) if (IsEnabled(s.Name)) Run(s.Name); }
            else StopAll();
        }

        public static List<Script> List()
        {
            var files = Directory.Exists(Folder) ? Directory.GetFiles(Folder, "*.py").Where(f => !string.Equals(Path.GetFileName(f), Helper, StringComparison.OrdinalIgnoreCase)).OrderBy(f => f).ToList() : new List<string>();
            lock (Scripts)
            {
                foreach (var f in files) if (!Scripts.ContainsKey(Path.GetFileName(f))) Scripts[Path.GetFileName(f)] = new Script { Name = Path.GetFileName(f), File = f };
                return Scripts.Values.Where(s => s.Status == State.Running || files.Contains(s.File)).OrderBy(s => s.Name).ToList();
            }
        }

        static Script Get(string name) { List(); lock (Scripts) return Scripts.TryGetValue(name, out var s) ? s : null; }

        public static void SetEnabled(string name, bool on)
        {
            var set = EnabledSet();
            if (on) set.Add(name); else set.Remove(name);
            AccountManager.General.Set("RejoinScriptsOn", string.Join(",", set));
            AccountManager.IniSettings.Save("SpawnlineSettings.ini");
            if (on && On) Run(name); else if (!on) Stop(name);
            var s = Get(name); if (s != null) Changed?.Invoke(s);
        }

        public static void Run(string name)
        {
            var s = Get(name);
            if (s == null || s.Status == State.Running) return;
            if (!On) { Add(s, "Turn on Auto Rejoin first."); return; }
            string python = Python();
            if (python == null) { Fail(s, "Python not found. Install it from python.org or set the Python path in Settings."); return; }

            var info = new ProcessStartInfo(python, $"-u \"{s.File}\"")
            {
                UseShellExecute = false, CreateNoWindow = true, WorkingDirectory = Folder,
                RedirectStandardOutput = true, RedirectStandardError = true,
                StandardOutputEncoding = System.Text.Encoding.UTF8, StandardErrorEncoding = System.Text.Encoding.UTF8,
            };
            info.EnvironmentVariables["SPAWNLINE_PORT"] = ControlServer.Port.ToString();
            info.EnvironmentVariables["SPAWNLINE_TOKEN"] = ControlServer.CurrentToken;
            info.EnvironmentVariables["PYTHONIOENCODING"] = "utf-8";
            info.EnvironmentVariables["PYTHONUNBUFFERED"] = "1";

            try
            {
                var p = new Process { StartInfo = info, EnableRaisingEvents = true };
                p.OutputDataReceived += (o, e) => { if (e.Data != null) Add(s, e.Data); };
                p.ErrorDataReceived += (o, e) => { if (e.Data != null) Add(s, e.Data); };
                p.Exited += (o, e) => Exited(s, p);
                lock (s) // Exited waits until the job and state are set, even if the script ends at once
                {
                    p.Start();
                    s.Job = KillTogether(p); // python.exe is started directly (no py.exe in between), so it is in the job before it can start anything
                    s.Proc = p; s.Pid = p.Id; s.Started = DateTime.Now; s.StopAsked = false; s.Status = State.Running;
                    p.BeginOutputReadLine(); p.BeginErrorReadLine();
                }
                Add(s, $"--- started {s.Started:HH:mm:ss} (pid {p.Id}) ---");
                Program.Logger.Info($"Rejoin script {s.Name} started");
            }
            catch (Exception x) { Fail(s, "Could not start: " + x.Message); }
        }

        static void Fail(Script s, string why)
        {
            s.Status = State.Crashed;
            Program.Logger.Warn($"Rejoin script {s.Name}: {why}");
            Add(s, why);
        }

        public static void Stop(string name)
        {
            var s = Get(name);
            if (s == null || s.Status != State.Running) return;
            s.StopAsked = true;
            End(s);
        }

        public static void StopAll() { lock (Scripts) foreach (var s in Scripts.Values.ToList()) if (s.Status == State.Running) { s.StopAsked = true; End(s); } }

        static void End(Script s)
        {
            try { if (s.Job != IntPtr.Zero) TerminateJobObject(s.Job, 1); else s.Proc?.Kill(); } catch { }
        }

        static void Exited(Script s, Process p)
        {
            int code; try { code = p.ExitCode; } catch { code = -1; }
            bool crashed;
            lock (s)
            {
                if (s.Job != IntPtr.Zero) { CloseHandle(s.Job); s.Job = IntPtr.Zero; }
                s.ExitCode = code; s.Proc = null;
                crashed = !s.StopAsked && code != 0;
                s.Status = crashed ? State.Crashed : State.Stopped;
            }
            Add(s, s.StopAsked ? "--- stopped ---" : $"--- exited with code {code} ---");
            if (!crashed) return;
            Program.Logger.Warn($"Rejoin script {s.Name} crashed (exit code {code})");
            if (!(On && RestartCrashed && IsEnabled(s.Name))) return;
            lock (s.Restarts)
            {
                s.Restarts.RemoveAll(t => (DateTime.Now - t).TotalHours >= 1);
                if (s.Restarts.Count >= MaxRestartsPerHour) { Add(s, $"--- not restarting: {MaxRestartsPerHour} restarts in the last hour ---"); return; }
                s.Restarts.Add(DateTime.Now);
            }
            Add(s, "--- restarting in 5 s ---");
            Task.Delay(5000).ContinueWith(_ => { if (On && IsEnabled(s.Name) && s.Status == State.Crashed) Run(s.Name); });
        }

        static void Add(Script s, string line)
        {
            lock (s.Log) { s.Total++; s.Log.Add(line); if (s.Log.Count > LogLines) s.Log.RemoveRange(0, s.Log.Count - LogLines); }
            Changed?.Invoke(s);
        }

        // ---------- Python ----------

        /// <summary>The Python setting, else python.exe behind the py launcher, else python.exe on PATH (not the Microsoft Store alias).</summary>
        public static string Python()
        {
            string set = AccountManager.General.Exists("PythonPath") ? AccountManager.General.Get<string>("PythonPath").Trim().Trim('"') : "";
            if (set.Length > 0) return File.Exists(set) ? set : null;
            return Detected ?? (Detected = Detect());
        }
        static string Detected;

        static string Detect()
        {
            // Real interpreters first: the Python install manager's bin\python.exe shim and py.exe start python as a second process,
            // and the shim refuses to start from a 32-bit process ("Access is denied"). Each candidate must run and name its python.exe.
            string local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
            var found = new List<string>();
            foreach (var root in new[] { Path.Combine(local, "Python"), Path.Combine(local, "Programs", "Python") })
                try { found.AddRange(Directory.GetDirectories(root).OrderByDescending(d => d, StringComparer.OrdinalIgnoreCase).Select(d => Path.Combine(d, "python.exe")).Where(File.Exists)); } catch { }
            found.Add(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "py.exe"));
            foreach (var dir in (Environment.GetEnvironmentVariable("PATH") ?? "").Split(';'))
                if (dir.Trim().Length > 0 && dir.IndexOf("WindowsApps", StringComparison.OrdinalIgnoreCase) < 0)
                    foreach (var exe in new[] { "python.exe", "py.exe" }) try { found.Add(Path.Combine(dir.Trim(), exe)); } catch { }
            foreach (var exe in found.Distinct(StringComparer.OrdinalIgnoreCase))
            {
                if (!File.Exists(exe)) continue;
                try
                {
                    var p = Process.Start(new ProcessStartInfo(exe, (exe.EndsWith("py.exe", StringComparison.OrdinalIgnoreCase) ? "-3 " : "") + "-c \"import sys; print(sys.executable)\"") { UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true });
                    string real = p.StandardOutput.ReadToEnd().Trim(); p.WaitForExit(5000);
                    if (File.Exists(real)) return real;
                }
                catch { } // shim that cannot start from here: try the next one
            }
            return null;
        }

        // ---------- bundled files ----------

        /// <summary>spawnline.py and README.md are always the current version; the example scripts are written only when missing, so user edits stay.</summary>
        static void WriteBundledFiles()
        {
            Directory.CreateDirectory(Folder);
            var asm = typeof(RejoinScripts).Assembly;
            foreach (var res in asm.GetManifestResourceNames().Where(r => r.StartsWith("rejoin-scripts/")))
            {
                string name = res.Substring("rejoin-scripts/".Length), path = Path.Combine(Folder, name);
                bool ours = name == Helper || name == "README.md";
                if (File.Exists(path) && !ours) continue;
                using (var src = asm.GetManifestResourceStream(res))
                using (var ms = new MemoryStream())
                {
                    src.CopyTo(ms);
                    if (File.Exists(path) && File.ReadAllBytes(path).SequenceEqual(ms.ToArray())) continue;
                    File.WriteAllBytes(path, ms.ToArray());
                }
            }
        }

        // ---------- job object ----------

        static IntPtr KillTogether(Process p)
        {
            IntPtr job = CreateJobObject(IntPtr.Zero, null);
            if (job == IntPtr.Zero) return IntPtr.Zero;
            var info = new JOBOBJECT_EXTENDED_LIMIT_INFORMATION { BasicLimitInformation = new JOBOBJECT_BASIC_LIMIT_INFORMATION { LimitFlags = 0x2000 } }; // JOB_OBJECT_LIMIT_KILL_ON_JOB_CLOSE
            int size = Marshal.SizeOf(info);
            IntPtr ptr = Marshal.AllocHGlobal(size);
            try
            {
                Marshal.StructureToPtr(info, ptr, false);
                if (!SetInformationJobObject(job, 9, ptr, (uint)size) || !AssignProcessToJobObject(job, p.Handle)) { CloseHandle(job); return IntPtr.Zero; } // 9 = ExtendedLimitInformation
            }
            finally { Marshal.FreeHGlobal(ptr); }
            return job;
        }

        [StructLayout(LayoutKind.Sequential)]
        struct JOBOBJECT_BASIC_LIMIT_INFORMATION { public long PerProcessUserTimeLimit, PerJobUserTimeLimit; public uint LimitFlags; public UIntPtr MinimumWorkingSetSize, MaximumWorkingSetSize; public uint ActiveProcessLimit; public UIntPtr Affinity; public uint PriorityClass, SchedulingClass; }
        [StructLayout(LayoutKind.Sequential)]
        struct IO_COUNTERS { public ulong ReadOperationCount, WriteOperationCount, OtherOperationCount, ReadTransferCount, WriteTransferCount, OtherTransferCount; }
        [StructLayout(LayoutKind.Sequential)]
        struct JOBOBJECT_EXTENDED_LIMIT_INFORMATION { public JOBOBJECT_BASIC_LIMIT_INFORMATION BasicLimitInformation; public IO_COUNTERS IoInfo; public UIntPtr ProcessMemoryLimit, JobMemoryLimit, PeakProcessMemoryUsed, PeakJobMemoryUsed; }

        [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] static extern IntPtr CreateJobObject(IntPtr attributes, string name);
        [DllImport("kernel32.dll")] static extern bool SetInformationJobObject(IntPtr job, int infoClass, IntPtr info, uint length);
        [DllImport("kernel32.dll")] static extern bool AssignProcessToJobObject(IntPtr job, IntPtr process);
        [DllImport("kernel32.dll")] static extern bool TerminateJobObject(IntPtr job, uint exitCode);
        [DllImport("kernel32.dll")] static extern bool CloseHandle(IntPtr h);
    }
}
