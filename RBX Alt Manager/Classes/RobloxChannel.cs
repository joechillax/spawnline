using System;
using System.Net.Http;
using System.Text.RegularExpressions;
using System.Threading.Tasks;

namespace RBX_Alt_Manager.Classes
{
    /// <summary>Roblox deployment channel for Spawnline's own launches (Settings > Roblox).
    /// The launch link carries channel:&lt;name&gt; (empty for production); the Roblox launcher downloads that build.
    /// Never change (default): always this channel. Off: each account's channel as Roblox reports it (v2/user-channel).</summary>
    internal static class RobloxChannel
    {
        static readonly HttpClient Http = new HttpClient { Timeout = TimeSpan.FromSeconds(8) };

        /// <summary>Trimmed, lower case; empty and Roblox's "LIVE" name both mean production.</summary>
        internal static string Normalize(string channel)
        {
            string c = (channel ?? "").Trim().ToLowerInvariant();
            return c.Length == 0 || c == "live" ? "production" : c;
        }

        internal static bool Valid(string channel) => Regex.IsMatch(Normalize(channel), @"^[a-z0-9_\-]{1,50}$");

        public static string Setting => Normalize(AccountManager.General.Exists("RobloxChannel") ? AccountManager.General.Get<string>("RobloxChannel") : "");
        public static bool NeverChange => !AccountManager.General.Exists("RobloxChannelNeverChange") || AccountManager.General.Get<bool>("RobloxChannelNeverChange");
        public static bool IsProduction => Setting == "production" && NeverChange;

        /// <summary>The value after "channel:" in the launch link for this account.</summary>
        public static async Task<string> LinkValueAsync(Account account)
        {
            string c = Setting;
            if (!NeverChange)
                try
                {
                    var r = await AccountManager.MainClient.ExecuteAsync(account.MakeRequest("https://clientsettings.roblox.com/v2/user-channel?binaryType=WindowsPlayer"));
                    var m = Regex.Match(r.Content ?? "", "\"channelName\"\\s*:\\s*\"([^\"]*)\"");
                    if (r.IsSuccessful && m.Success) c = Normalize(m.Groups[1].Value);
                }
                catch (Exception x) { Program.Logger.Warn("Roblox channel: " + x.Message); } // keep the setting
            return c == "production" ? "" : c;
        }

        /// <summary>Version, VersionGuid and upload time of a channel's Windows player. Channels other than production need an enrolled account's cookie.</summary>
        public static async Task<(string Version, string Guid, DateTime? Time)> InfoAsync(string channel)
        {
            channel = Normalize(channel);
            string body;
            if (channel == "production")
                body = await Http.GetStringAsync("https://clientsettingscdn.roblox.com/v2/client-version/WindowsPlayer/channel/LIVE");
            else
            {
                var a = AccountManager.LastValidAccount ?? throw new Exception("needs a logged-in account");
                var r = await AccountManager.MainClient.ExecuteAsync(a.MakeRequest("https://clientsettings.roblox.com/v2/client-version/WindowsPlayer/channel/" + Uri.EscapeDataString(channel)));
                if (!r.IsSuccessful) throw new Exception(r.StatusCode == System.Net.HttpStatusCode.Forbidden || (r.Content ?? "").Contains("Not authorized") ? "not a channel your accounts can use" : "Roblox answered " + (int)r.StatusCode);
                body = r.Content;
            }
            string version = Regex.Match(body, "\"version\"\\s*:\\s*\"([^\"]*)\"").Groups[1].Value;
            string guid = Regex.Match(body, "\"clientVersionUpload\"\\s*:\\s*\"([^\"]*)\"").Groups[1].Value;
            if (guid.Length == 0) throw new Exception("no version for this channel");
            DateTime? time = null;
            try
            {
                string manifest = "https://setup.rbxcdn.com/" + (channel == "production" ? "" : "channel/" + channel + "/") + guid + "-rbxPkgManifest.txt";
                using (var head = await Http.SendAsync(new HttpRequestMessage(HttpMethod.Head, manifest)))
                    time = head.Content.Headers.LastModified?.LocalDateTime;
            }
            catch { } // time is optional
            return (version, guid, time);
        }
    }
}
