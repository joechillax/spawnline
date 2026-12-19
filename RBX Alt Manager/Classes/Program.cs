using log4net;
using Microsoft.Win32;
using RBX_Alt_Manager.Properties;
using System;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Net.Http;
using System.Reflection;
using System.Security.Principal;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace RBX_Alt_Manager
{
    static class Program
    {
        /// <summary>
        /// The main entry point for the application.
        /// </summary>

        public static readonly ILog Logger = LogManager.GetLogger("Spawnline");
        public static bool Closed = false; // RobloxProcess.cs would cause the program to chill in the background as long roblox was also running
        public static bool Elevated;
        public static float Scale
        {
            get
            {
                float _Scale = (AccountManager.General != null && AccountManager.General.Exists("WindowScale")) ? AccountManager.General.Get<float>("WindowScale") : 0f;

                if (_Scale > 3f) AccountManager.General.RemoveProperty("WindowScale");

                if (_Scale > 0 && _Scale <= 3)
                    return AccountManager.General.Get<float>("WindowScale");

                return 1f;
            }
        }

        public static bool ScaleFonts
        {
            get
            {
                if (AccountManager.General != null && AccountManager.General.Exists("ScaleFonts"))
                    return AccountManager.General.Get<bool>("ScaleFonts");

                return true;
            }
        }

        public const string ShowWindowSignal = "Spawnline_ShowWindow"; // a second launch sets this so the running copy comes out of the tray
        public static readonly System.Drawing.Icon AppIcon = LoadIcon();
        public static readonly System.Drawing.Image LogoImage = LoadLogo();

        private static System.Drawing.Icon LoadIcon()
        {
            try { using (var s = Assembly.GetExecutingAssembly().GetManifestResourceStream("Spawnline.ico")) return new System.Drawing.Icon(s); } catch { return null; }
        }

        private static System.Drawing.Image LoadLogo()
        {
            try { using (var s = Assembly.GetExecutingAssembly().GetManifestResourceStream("Spawnline.logo.png")) return new System.Drawing.Bitmap(System.Drawing.Image.FromStream(s)); } catch { return null; }
        }

#if !DEBUG
        private static readonly Mutex mutex = new Mutex(false, "{93b3858f-3dac-4dc0-99cb-0476efc5adce}") /* taken once by WaitOne below, so one ReleaseMutex frees it for the post-update restart */;
#endif

        [STAThread]
        static void Main(params string[] Arguments)
        {
            // settings files from Roblox Account Manager / older Spawnline builds get the Spawnline names once
            foreach (var (from, to) in new[] { ("RAMSettings.ini", "SpawnlineSettings.ini"), ("RAMTheme.ini", "SpawnlineTheme.ini") })
                try { if (File.Exists(from) && !File.Exists(to)) File.Move(from, to); } catch { }

            // Every form that sets no icon of its own shows the Spawnline logo.
            try { if (AppIcon != null) typeof(Form).GetField("defaultIcon", BindingFlags.NonPublic | BindingFlags.Static)?.SetValue(null, AppIcon); } catch { }

            // Spawnline is the Roblox launcher: browsers and Discord open links with Spawnline.exe --player "<link>" (Classes/RobloxInstaller.cs)
            if (Arguments.Length >= 1 && Arguments[0] == "--player") { Classes.PlayerLaunch.Run(Arguments.Length > 1 ? Arguments[1] : ""); return; }

            try
            {
                if (Directory.GetParent(Path.GetDirectoryName(Assembly.GetExecutingAssembly().Location)).FullName.Contains(Path.GetTempPath().Remove(Path.GetTempPath().Length - 1)))
                {
                    MessageBox.Show("Spawnline must be extracted in order to function correctly!", "Spawnline", MessageBoxButtons.OK);
                    Environment.Exit(1);
                }
            }
            catch { }

            try
            {
                if (new WindowsPrincipal(WindowsIdentity.GetCurrent()).IsInRole(WindowsBuiltInRole.Administrator))
                    Elevated = true;            }
            catch { }

#if !DEBUG
            if (!File.Exists($"{Application.ExecutablePath}.config"))
            {
                var Parent = Directory.GetParent(Application.ExecutablePath);
                var Files = Parent.GetFiles();

                if (!File.Exists(Path.Combine(Parent.FullName, "AccountData.json")) && Files.Length > 1)
                {
                    if (!Utilities.YesNoPrompt("Spawnline", "It is recommended you install Spawnline to it's own folder", "Skip this check and install here anyways?", false))
                        Environment.Exit(4);
                }
            }
#endif

            Application.ApplicationExit += (s, e) => Closed = true;

            if (!File.Exists(Path.Combine(Environment.CurrentDirectory, "SpawnlineTheme.ini")))
                File.WriteAllText(Path.Combine(Environment.CurrentDirectory, "SpawnlineTheme.ini"), Resources.DefaultTheme);

            if (!(Arguments.Length == 1 && Arguments[0] == "-restart"))
            {
                string AppConfigPath = $"{Application.ExecutablePath}.config";
                string LogConfigPath = Path.Combine(Environment.CurrentDirectory, "log4.config");
                string AppConfigHash = Utilities.FileSHA256(AppConfigPath);
                string LogConfigHash = Utilities.FileSHA256(LogConfigPath);

                bool AppConfigValid = File.Exists(AppConfigPath) && AppConfigHash == Resources.AppConfigHash;
                bool Log4ConfigValid = File.Exists(LogConfigPath) && LogConfigHash == Resources.Log4ConfigHash;

                if (!AppConfigValid || !Log4ConfigValid)
                {
                    Logger.Warn($"Restarting app due to config hash mismatch\n[App.config]\n\tCurrent:  {AppConfigHash}\n\tExpected: {Resources.AppConfigHash}\n[log4.config]\n\tCurrent:  {LogConfigHash}\n\tExpected: {Resources.Log4ConfigHash}");

                    File.WriteAllBytes(AppConfigPath, Resources.App);
                    File.WriteAllBytes(LogConfigPath, Resources.log4);

                    Process.Start(Application.ExecutablePath, "-restart");
                    Environment.Exit(0);
                }
            }

            if (!File.Exists(Path.Combine(Environment.CurrentDirectory, "libsodium.dll")))
                File.WriteAllBytes(Path.Combine(Environment.CurrentDirectory, "libsodium.dll"), Resources.libsodium);

            const string subkey = @"SOFTWARE\Microsoft\NET Framework Setup\NDP\v4\Full\";

            using (var ndpKey = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, RegistryView.Registry32)?.OpenSubKey(subkey))
            {
                if (ndpKey == null || ndpKey.GetValue("Release") == null || (int)ndpKey.GetValue("Release") < 461808)
                {
                    if (MessageBox.Show("Failed to detect .NET Framework 4.7.2, would you like to install it now?\n(Required in order to use the account manager)\nIn case this error persists, fully re-install the account manager.", "Spawnline", MessageBoxButtons.YesNo, MessageBoxIcon.Warning) == DialogResult.Yes)
                        Process.Start("https://dotnet.microsoft.com/en-us/download/dotnet-framework");
                }
            }

#if !DEBUG
            if (mutex.WaitOne(TimeSpan.Zero, true))
            {
#endif
                bool Restart = false;
                try
                {
#if !DEBUG
                    if (Classes.SelfUpdate.TryUpdate()) { Restart = true; return; } // new exe is in place: start it once the mutex is free
#endif
                    string CookiesFile = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), @"Roblox\LocalStorage\RobloxCookies.dat");
                    bool Apply773Fix = !(string.IsNullOrEmpty(CookiesFile) || !File.Exists(CookiesFile) || File.Exists(Path.Combine(Environment.CurrentDirectory, "no773fix.txt")));

                    if (!Apply773Fix) Logger.Error($"Not applying 773 error fix | Cookies File Exists: {File.Exists(CookiesFile)} | User No Fix File Exists: {File.Exists(Path.Combine(Environment.CurrentDirectory, "no773fix.txt"))}");

                    if (Apply773Fix) try { using (new FileStream(CookiesFile, FileMode.Open, FileAccess.ReadWrite, FileShare.None)) { } } catch { Apply773Fix = false; } // Check if the file is already locked by another program

                    FileStream cookieLock = null; if (Apply773Fix) try { cookieLock = new FileStream(CookiesFile, FileMode.Open, FileAccess.ReadWrite, FileShare.None); } catch { Logger.Warn("773 fix: cookies file got locked by another program, running without the fix"); }
                    using (cookieLock)
                    {
                        Application.EnableVisualStyles();
                        Application.SetCompatibleTextRenderingDefault(false);
                        Application.Run(new AccountManager());
                    }
                }
#if DEBUG
            finally { }
#else
                finally
                {
                    mutex.ReleaseMutex();
                    if (Restart) Process.Start(new ProcessStartInfo(Application.ExecutablePath) { WorkingDirectory = Environment.CurrentDirectory });
                }
            }
            else
            {
                try { EventWaitHandle.OpenExisting(ShowWindowSignal).Set(); } // bring the running copy forward instead of an error
                catch { MessageBox.Show("Spawnline is already running!", "Spawnline", MessageBoxButtons.OK, MessageBoxIcon.Error); }
            }
#endif
        }
    }
}