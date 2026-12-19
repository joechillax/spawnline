using Microsoft.Win32.SafeHandles;
using System;
using System.Runtime.InteropServices;

namespace RBX_Alt_Manager.Classes
{
    /// <summary>Handles to Roblox processes with only the rights a feature needs. Never Process.Handle on a Roblox client:
    /// that asks for every right (PROCESS_ALL_ACCESS, memory included), which anti-cheat can see. Spawnline never reads or writes Roblox's memory.</summary>
    internal static class LimitedHandle
    {
        public const uint QueryLimited = 0x1000, SetQuota = 0x0100, SetInformation = 0x0200, Synchronize = 0x00100000;

        [DllImport("kernel32.dll", SetLastError = true)] static extern SafeProcessHandle OpenProcess(uint access, bool inherit, int pid);
        [DllImport("kernel32.dll")] static extern bool GetExitCodeProcess(SafeProcessHandle process, out uint code);

        /// <summary>Null when the process is gone or the rights are refused.</summary>
        public static SafeProcessHandle Open(int pid, uint access)
        {
            var h = OpenProcess(access, false, pid);
            if (h.IsInvalid) { h.Dispose(); return null; }
            return h;
        }

        /// <summary>Exit code, or null while it runs (STILL_ACTIVE) or when unknown.</summary>
        public static uint? ExitCode(SafeProcessHandle h) => h != null && GetExitCodeProcess(h, out uint c) && c != 259 ? c : (uint?)null;
    }
}
