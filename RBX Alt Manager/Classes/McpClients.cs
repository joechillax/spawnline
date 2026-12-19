using Newtonsoft.Json.Linq;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;

namespace RBX_Alt_Manager.Classes
{
    /// <summary>Adds Spawnline's MCP server (&lt;Spawnline&gt;\mcp\spawnline_mcp.py, run by Python) to AI apps on this PC:
    /// Claude Code, Claude Desktop, Cursor, VS Code, Windsurf, Codex, Gemini CLI, LM Studio. Each config file gets a "spawnline" entry; other entries stay.</summary>
    internal static class McpClients
    {
        internal class App { public string Name, File, Root, Kind; public bool Installed, Connected; } // Kind: json (mcpServers), vscode (servers + type), toml (Codex)

        static string Home => Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        static string Roaming => Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
        public static string Script => Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "mcp", "spawnline_mcp.py");

        public static List<App> Apps()
        {
            var list = new List<App>
            {
                new App { Name = "Claude Code", File = Path.Combine(Home, ".claude.json"), Root = Path.Combine(Home, ".claude"), Kind = "json" },
                new App { Name = "Claude Desktop", File = Path.Combine(Roaming, "Claude", "claude_desktop_config.json"), Root = Path.Combine(Roaming, "Claude"), Kind = "json" },
                new App { Name = "Cursor", File = Path.Combine(Home, ".cursor", "mcp.json"), Root = Path.Combine(Home, ".cursor"), Kind = "json" },
                new App { Name = "VS Code", File = Path.Combine(Roaming, "Code", "User", "mcp.json"), Root = Path.Combine(Roaming, "Code", "User"), Kind = "vscode" },
                new App { Name = "Windsurf", File = Path.Combine(Home, ".codeium", "windsurf", "mcp_config.json"), Root = Path.Combine(Home, ".codeium", "windsurf"), Kind = "json" },
                new App { Name = "Codex", File = Path.Combine(Home, ".codex", "config.toml"), Root = Path.Combine(Home, ".codex"), Kind = "toml" },
                new App { Name = "Gemini CLI", File = Path.Combine(Home, ".gemini", "settings.json"), Root = Path.Combine(Home, ".gemini"), Kind = "json" },
                new App { Name = "LM Studio", File = Path.Combine(Home, ".lmstudio", "mcp.json"), Root = Path.Combine(Home, ".lmstudio"), Kind = "json" },
            };
            foreach (var a in list)
            {
                a.Installed = Directory.Exists(a.Root) || File.Exists(a.File);
                try { a.Connected = File.Exists(a.File) && File.ReadAllText(a.File).Contains("spawnline_mcp.py"); } catch { }
            }
            return list;
        }

        /// <summary>Writes the MCP server script next to Spawnline.exe (always the bundled version).</summary>
        public static void WriteScript()
        {
            Directory.CreateDirectory(Path.GetDirectoryName(Script));
            using (var src = typeof(McpClients).Assembly.GetManifestResourceStream("mcp/spawnline_mcp.py"))
            using (var dst = File.Create(Script)) src.CopyTo(dst);
        }

        /// <summary>The config text after adding (or updating) the spawnline entry.</summary>
        internal static string Merge(string kind, string current, string python, string script)
        {
            if (kind == "toml")
            {
                string block = $"[mcp_servers.spawnline]\ncommand = {Toml(python)}\nargs = [{Toml(script)}]\n";
                string text = (current ?? "").Replace("\r\n", "\n");
                var old = new Regex(@"^\[mcp_servers\.spawnline\]\n(?:(?!\[).*\n?)*", RegexOptions.Multiline);
                if (old.IsMatch(text)) return old.Replace(text, block.Replace("$", "$$") + "\n", 1).TrimEnd('\n') + "\n";
                return (text.Length > 0 && !text.EndsWith("\n") ? text + "\n" : text) + (text.Length > 0 ? "\n" : "") + block;
            }
            var root = string.IsNullOrWhiteSpace(current) ? new JObject() : JObject.Parse(current);
            string key = kind == "vscode" ? "servers" : "mcpServers";
            if (!(root[key] is JObject servers)) root[key] = servers = new JObject();
            var entry = new JObject();
            if (kind == "vscode") entry["type"] = "stdio";
            entry["command"] = python;
            entry["args"] = new JArray(script);
            servers["spawnline"] = entry;
            return root.ToString(Newtonsoft.Json.Formatting.Indented);
        }

        static string Toml(string s) => "'" + s.Replace("'", "") + "'"; // literal string: backslashes stay as they are

        /// <summary>Adds Spawnline to one app (a .bak copy of its config is kept). Throws with a readable message.</summary>
        public static void Connect(App app)
        {
            string python = RejoinScripts.Python() ?? throw new Exception("Python was not found. Install Python 3 (python.org), or set its path in Settings > Auto Rejoin.");
            WriteScript();
            string current = File.Exists(app.File) ? File.ReadAllText(app.File) : "";
            string next;
            try { next = Merge(app.Kind, current, python, Script); }
            catch (Newtonsoft.Json.JsonException) { throw new Exception($"{app.Name}'s settings file is not valid JSON, so Spawnline left it alone:\n{app.File}"); }
            Directory.CreateDirectory(Path.GetDirectoryName(app.File));
            if (current.Length > 0) File.Copy(app.File, app.File + ".bak", true);
            File.WriteAllText(app.File, next);
            Program.Logger.Info($"MCP: added Spawnline to {app.Name} ({app.File})");
        }

        /// <summary>The usual mcpServers JSON, for apps not in the list.</summary>
        public static string ConfigText()
        {
            WriteScript();
            return Merge("json", "", RejoinScripts.Python() ?? "python", Script);
        }
    }
}
