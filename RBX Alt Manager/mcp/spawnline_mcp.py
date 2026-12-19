r"""Spawnline MCP server: lets an AI app (Claude, Cursor, VS Code, Windsurf, Codex, Gemini CLI, LM Studio...) read, click and screenshot Spawnline without moving the mouse.

Talks to the app's local control API (Classes/ControlServer.cs, http://localhost:7964).
Turn it on in Spawnline: Settings > Developer > "Allow AI app control (MCP)", then "Connect AI apps" adds this server to the apps it finds.
Spawnline writes this file to <Spawnline>\mcp\spawnline_mcp.py. Standard library only. Manual setup: command python, argument "<this file>".
"""
import base64, json, os, sys, urllib.parse, urllib.request

PORT = 7964
EXE_DIR = os.environ.get("SPAWNLINE_DIR") or os.path.dirname(os.path.dirname(os.path.abspath(__file__)))  # <Spawnline>\mcp\this file


def call(path, **query):
    token_file = os.path.join(EXE_DIR, "spawnline-control.token")
    if not os.path.exists(token_file):
        raise RuntimeError("Spawnline control is off. Turn on Settings > Developer > 'Allow AI app control (MCP)'.")
    token = open(token_file, encoding="utf-8").read().strip()
    q = urllib.parse.urlencode({k: v for k, v in query.items() if v is not None})
    req = urllib.request.Request(f"http://localhost:{PORT}/{path}?{q}", headers={"X-Spawnline-Token": token})
    try:
        with urllib.request.urlopen(req, timeout=20) as r:
            return json.loads(r.read().decode("utf-8"))
    except urllib.error.HTTPError as e:
        raise RuntimeError(json.loads(e.read().decode("utf-8")).get("error", str(e)))
    except urllib.error.URLError:
        raise RuntimeError("Spawnline is not running, or AI app control is off in Settings > Developer.")


WIN = {"window": {"type": "string", "description": "Window title (e.g. 'Settings', 'Server list'). Empty = main window."}}
TOOLS = [
    ("get_state", "Status, place/job ids, selected accounts, open Roblox windows.", {}, lambda a: call("state")),
    ("list_accounts", "All accounts with status, login/ban health and selection.", {}, lambda a: call("accounts")),
    ("list_windows", "Open Spawnline windows.", {}, lambda a: call("windows")),
    ("list_controls", "Buttons, toggles and inputs visible in a window, with values.", WIN, lambda a: call("controls", window=a.get("window"))),
    ("click", "Press a button or flip a setting toggle by its visible text (e.g. 'Join', 'Settings', 'Unlock FPS'), or by control name (e.g. ServerPickButton).",
     {"text": {"type": "string"}, "name": {"type": "string"}, **WIN},
     lambda a: call("click", text=a.get("text"), name=a.get("name"), window=a.get("window"))),
    ("set_text", "Set an input by control name (PlaceID, JobID, SearchBox) or by setting title (e.g. 'Max FPS').",
     {"name": {"type": "string"}, "text": {"type": "string"}, **WIN},
     lambda a: call("settext", name=a["name"], text=a["text"], window=a.get("window"))),
    ("select_accounts", "Select accounts by username (comma separated). Empty clears.",
     {"accounts": {"type": "string"}}, lambda a: call("select", accounts=a.get("accounts", ""))),
    ("menu_click", "Click a context-menu item of the main window (card ••• menu, Add account ▾, Open in browser ▾) by text. Leave text empty to list them. Card actions apply to the selected accounts.",
     {"text": {"type": "string"}}, lambda a: call("menu", text=a.get("text"))),
    ("close_window", "Close a Spawnline popup window by title.", {"window": {"type": "string"}},
     lambda a: call("close", window=a["window"])),
    ("move_account", "Move an account card to a position (1 = first), same as dragging it. Saved.",
     {"account": {"type": "string"}, "position": {"type": "integer"}},
     lambda a: call("move", account=a["account"], position=a["position"])),
    ("read_log", "Last lines of Spawnline's log.txt (errors, update checks).", {"lines": {"type": "integer"}},
     lambda a: call("log", lines=a.get("lines"))),
    ("tile_windows", "Tile all Roblox windows on the screen (same as the Tile button). Returns how many.", {}, lambda a: call("tile")),
    ("list_clients", "Open Roblox clients: pid, account, window position/size, minimized, start time.", {}, lambda a: call("clients")),
    ("show_client", "Bring an account's Roblox window to the front.", {"account": {"type": "string"}},
     lambda a: call("showclient", account=a["account"])),
    ("get_settings", "All General settings (key -> value), e.g. AutoRejoin, UnlockFPS, TileOffscreen.", {}, lambda a: call("settings")),
    ("set_setting", "Set a General setting by key (true/false or a value). Open Settings windows show it after reopening.",
     {"key": {"type": "string"}, "value": {"type": "string"}}, lambda a: call("setsetting", key=a["key"], value=a["value"])),
    ("screenshot_client", "Picture of an account's Roblox window.", {"account": {"type": "string"}}, None),
    ("screenshot", "Picture of a Spawnline window (works even when covered).", WIN, None),
]
REQUIRED = {"move_account": ["account", "position"], "show_client": ["account"], "set_setting": ["key", "value"], "screenshot_client": ["account"], "set_text": ["name", "text"], "close_window": ["window"]}


def run_tool(name, args):
    if name == "screenshot_client":
        r = call("clientshot", account=args["account"])
        return [{"type": "text", "text": r["account"]}, {"type": "image", "data": r["png"], "mimeType": "image/png"}]
    if name == "screenshot":
        r = call("screenshot", window=args.get("window"))
        return [{"type": "text", "text": r["title"]}, {"type": "image", "data": r["png"], "mimeType": "image/png"}]
    fn = next(t[3] for t in TOOLS if t[0] == name)
    return [{"type": "text", "text": json.dumps(fn(args), indent=1, default=str)}]


def handle(msg):
    m, mid = msg.get("method"), msg.get("id")
    if m == "initialize":
        res = {"protocolVersion": msg["params"].get("protocolVersion", "2024-11-05"),
               "capabilities": {"tools": {}}, "serverInfo": {"name": "spawnline", "version": "1.0"}}
    elif m == "tools/list":
        res = {"tools": [{"name": n, "description": d,
                          "inputSchema": {"type": "object", "properties": p, "required": REQUIRED.get(n, [])}}
                         for n, d, p, _ in TOOLS]}
    elif m == "tools/call":
        try:
            res = {"content": run_tool(msg["params"]["name"], msg["params"].get("arguments") or {})}
        except Exception as e:
            res = {"content": [{"type": "text", "text": f"Error: {e}"}], "isError": True}
    elif m == "ping":
        res = {}
    else:
        if mid is None:
            return None  # notification
        return {"jsonrpc": "2.0", "id": mid, "error": {"code": -32601, "message": f"unknown method {m}"}}
    return {"jsonrpc": "2.0", "id": mid, "result": res}


if __name__ == "__main__":
    if sys.argv[1:] == ["--selftest"]:
        assert handle({"method": "tools/list", "id": 1})["result"]["tools"][0]["name"] == "get_state"
        assert handle({"method": "notifications/initialized"}) is None
        print("ok"); sys.exit(0)
    sys.stdin.reconfigure(encoding="utf-8"); sys.stdout.reconfigure(encoding="utf-8")  # Windows defaults to cp1252
    for line in sys.stdin:
        if line.strip():
            try: msg = json.loads(line)
            except ValueError: out = {"jsonrpc": "2.0", "id": None, "error": {"code": -32700, "message": "Parse error"}}
            else: out = handle(msg)
            if out is not None:
                sys.stdout.write(json.dumps(out) + "\n"); sys.stdout.flush()
