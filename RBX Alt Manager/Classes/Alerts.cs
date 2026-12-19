using Newtonsoft.Json.Linq;
using System;
using System.Net.Http;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading.Tasks;

namespace RBX_Alt_Manager.Classes
{
    /// <summary>Discord alerts (setting "DiscordWebhook", empty = off): disconnects, crashes and failed rejoins.</summary>
    internal static class Alerts
    {
        static readonly HttpClient Http = new HttpClient { Timeout = TimeSpan.FromSeconds(15) };
        static readonly Regex Valid = new Regex(@"^https://(ptb\.|canary\.)?(discord|discordapp)\.com/api/webhooks/\d+/[\w\-]+$");

        public static string Url => AccountManager.General.Exists("DiscordWebhook") ? AccountManager.General.Get<string>("DiscordWebhook").Trim() : "";
        public static bool On => Valid.IsMatch(Url);
        public static bool IsValid(string url) => string.IsNullOrWhiteSpace(url) || Valid.IsMatch(url.Trim());

        /// <summary>Fire and forget; failures only go to the log.</summary>
        public static void Send(string text) { if (On) _ = SendAsync(text); }

        public static async Task<string> SendAsync(string text, string url = null)
        {
            url = url ?? Url;
            if (!Valid.IsMatch(url ?? "")) return "Not a Discord webhook address.";
            try
            {
                var body = new JObject { ["username"] = "Spawnline", ["content"] = $"[{DateTime.Now:HH:mm}] {text}" };
                var r = await Http.PostAsync(url, new StringContent(body.ToString(), Encoding.UTF8, "application/json"));
                if (r.IsSuccessStatusCode) return null;
                Program.Logger.Warn($"Discord alert failed: {(int)r.StatusCode}");
                return $"Discord answered {(int)r.StatusCode} {r.ReasonPhrase}.";
            }
            catch (Exception x) { Program.Logger.Warn("Discord alert failed: " + x.Message); return x.Message; }
        }
    }
}
