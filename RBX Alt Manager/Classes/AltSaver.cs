using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading.Tasks;

namespace RBX_Alt_Manager.Classes
{
    /// <summary>Alt saver (setting "AltSaver"): background clients get low priority, efficiency mode, no sound and trimmed memory.</summary>
    internal static class AltSaver
    {
        public static bool On => AccountManager.General.Exists("AltSaver") && AccountManager.General.Get<bool>("AltSaver");

        static readonly HashSet<int> Saved = new HashSet<int>(); // clients currently in saver mode
        static readonly HashSet<int> Muted = new HashSet<int>();
        static int LastFront = -1;
        static DateTime NextTrim = DateTime.MinValue;
        static bool Trimming;
        static DateTime NextMute = DateTime.MinValue;

        [DllImport("user32.dll")] static extern IntPtr GetForegroundWindow();
        [DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(IntPtr h, out int pid);
        [DllImport("psapi.dll")] static extern bool EmptyWorkingSet(Microsoft.Win32.SafeHandles.SafeProcessHandle process);
        [DllImport("kernel32.dll")] static extern bool SetProcessInformation(Microsoft.Win32.SafeHandles.SafeProcessHandle process, int infoClass, ref PowerThrottling info, int size);

        [StructLayout(LayoutKind.Sequential)]
        struct PowerThrottling { public uint Version, ControlMask, StateMask; }

        // ProcessPowerThrottling = 4, PROCESS_POWER_THROTTLING_EXECUTION_SPEED = 1 (Windows 10 1709+; "efficiency mode" in Task Manager)
        static void Efficiency(Process p, bool on)
        {
            var info = new PowerThrottling { Version = 1, ControlMask = 1, StateMask = on ? 1u : 0u };
            try { using (var h = LimitedHandle.Open(p.Id, LimitedHandle.SetInformation)) if (h != null) SetProcessInformation(h, 4, ref info, Marshal.SizeOf(info)); } catch { }
        }

        /// <summary>UI timer tick (about every 0.5 s); cheap unless the front window changed.</summary>
        public static void Tick()
        {
            if (!On) { if (Saved.Count > 0 || Muted.Count > 0 || Dirty) RestoreAll(); return; }

            GetWindowThreadProcessId(GetForegroundWindow(), out int front);
            var clients = Process.GetProcessesByName("RobloxPlayerBeta");
            try { Run(clients, front); } finally { foreach (var p in clients) p.Dispose(); }
        }

        // set while any client is slowed or muted, so a Spawnline crash is undone at the next start
        static bool Dirty
        {
            get => AccountManager.General.Exists("AltSaverDirty") && AccountManager.General.Get<bool>("AltSaverDirty");
            set { if (Dirty != value) { AccountManager.General.Set("AltSaverDirty", value ? "true" : "false"); AccountManager.IniSettings.Save("SpawnlineSettings.ini"); } }
        }

        static void Run(Process[] clients, int front)
        {
            var live = new HashSet<int>(clients.Select(p => p.Id));
            Saved.RemoveWhere(id => !live.Contains(id));
            Muted.RemoveWhere(id => !live.Contains(id));

            if (live.Contains(front)) LastFront = front; // another app in front (Spawnline, Discord...): the last Roblox you used stays awake
            foreach (var p in clients)
            {
                bool background = p.Id != LastFront;
                if (background != Muted.Contains(p.Id))
                {
                    Audio.SetMute(p.Id, background);
                    if (background) Muted.Add(p.Id); else Muted.Remove(p.Id);
                }
                // A joining player is in the background before it can even receive focus.
                bool save = background && ClientReaper.PastStartup(p);
                if (save != Saved.Contains(p.Id)) Apply(p, save);
            }

            if (Saved.Count > 0 || Muted.Count > 0) Dirty = true;
            if (DateTime.UtcNow >= NextMute) // a client that starts its sound later gets muted too
            {
                NextMute = DateTime.UtcNow.AddSeconds(10);
                foreach (int id in Muted) Audio.SetMute(id, true);
            }

            if (DateTime.UtcNow >= NextTrim && !Trimming)
            {
                NextTrim = DateTime.UtcNow.AddMinutes(3);
                var ids = Saved.ToList();
                Trimming = true;
                Task.Run(() => { foreach (int id in ids) try { using (var h = LimitedHandle.Open(id, LimitedHandle.QueryLimited | LimitedHandle.SetQuota)) if (h != null) EmptyWorkingSet(h); } catch { } Trimming = false; });
            }
        }

        static void Apply(Process p, bool save)
        {
            try { p.PriorityClass = save ? ProcessPriorityClass.BelowNormal : ProcessPriorityClass.Normal; } catch { }
            Efficiency(p, save);
            if (save) Saved.Add(p.Id); else Saved.Remove(p.Id);
        }

        /// <summary>Puts every client back to normal priority with sound on.</summary>
        public static void RestoreAll()
        {
            bool all = Dirty; // after a crash Saved is empty: restore every client
            foreach (var p in Process.GetProcessesByName("RobloxPlayerBeta"))
                using (p)
                {
                    if (all || Saved.Contains(p.Id)) Apply(p, false);
                    if (all || Muted.Contains(p.Id)) Audio.SetMute(p.Id, false);
                }
            Saved.Clear(); Muted.Clear(); LastFront = -1;
            Dirty = false;
        }

        // Windows Core Audio: one session per process; mute is per session.
        static class Audio
        {
            public static void SetMute(int pid, bool mute)
            {
                try
                {
                    var enumerator = (IMMDeviceEnumerator)new MMDeviceEnumerator();
                    if (enumerator.GetDefaultAudioEndpoint(0, 1, out var device) != 0) return; // eRender, eMultimedia
                    var iid = typeof(IAudioSessionManager2).GUID;
                    if (device.Activate(ref iid, 23, IntPtr.Zero, out object o) != 0) return; // CLSCTX_ALL
                    var manager = (IAudioSessionManager2)o;
                    if (manager.GetSessionEnumerator(out var sessions) != 0) return;
                    sessions.GetCount(out int count);
                    for (int i = 0; i < count; i++)
                    {
                        if (sessions.GetSession(i, out var control) != 0) continue;
                        if (control is IAudioSessionControl2 c2 && c2.GetProcessId(out uint id) == 0 && id == pid && control is ISimpleAudioVolume volume)
                        {
                            var ctx = Guid.Empty;
                            volume.SetMute(mute, ref ctx);
                        }
                    }
                }
                catch (Exception x) { Program.Logger.Warn("Alt saver mute: " + x.Message); }
            }

            [ComImport, Guid("BCDE0395-E52F-467C-8E3D-C4579291692E")] class MMDeviceEnumerator { }

            [ComImport, Guid("A95664D2-9614-4F35-A746-DE8DB63617E6"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
            interface IMMDeviceEnumerator
            {
                int NotImpl1();
                [PreserveSig] int GetDefaultAudioEndpoint(int dataFlow, int role, out IMMDevice device);
            }

            [ComImport, Guid("D666063F-1587-4E43-81F1-B948E807363F"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
            interface IMMDevice
            {
                [PreserveSig] int Activate(ref Guid iid, int clsCtx, IntPtr activationParams, [MarshalAs(UnmanagedType.IUnknown)] out object o);
            }

            [ComImport, Guid("77AA99A0-1BD6-484F-8BC7-2C654C9A9B6F"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
            interface IAudioSessionManager2
            {
                int NotImpl1(); int NotImpl2();
                [PreserveSig] int GetSessionEnumerator(out IAudioSessionEnumerator e);
            }

            [ComImport, Guid("E2F5BB11-0570-40CA-ACDD-3AA01277DEE8"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
            interface IAudioSessionEnumerator
            {
                [PreserveSig] int GetCount(out int count);
                [PreserveSig] int GetSession(int index, out IAudioSessionControl session);
            }

            [ComImport, Guid("F4B1A599-7266-4319-A8CA-E70ACB11E8CD"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
            interface IAudioSessionControl { }

            [ComImport, Guid("bfb7ff88-7239-4fc9-8fa2-07c950be9c6d"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
            interface IAudioSessionControl2
            {
                // IAudioSessionControl (9 methods), then IAudioSessionControl2
                int N1(); int N2(); int N3(); int N4(); int N5(); int N6(); int N7(); int N8(); int N9();
                int N10(); int N11();
                [PreserveSig] int GetProcessId(out uint pid);
            }

            [ComImport, Guid("87CE5498-68D6-44E5-9215-6DA47EF883D8"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
            interface ISimpleAudioVolume
            {
                int N1(); int N2();
                [PreserveSig] int SetMute([MarshalAs(UnmanagedType.Bool)] bool mute, ref Guid context);
            }
        }
    }
}
