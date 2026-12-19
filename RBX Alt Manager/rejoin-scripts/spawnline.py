"""Spawnline script API: a small wrapper, standard library only.

Spawnline starts your script with SPAWNLINE_PORT and SPAWNLINE_TOKEN set. When you run a
script yourself (for testing), the token is read from spawnline-control.token next to
Spawnline.exe. Spawnline rewrites this file on update, so do not edit it.
"""
import json
import os
import urllib.error
import urllib.parse
import urllib.request

__all__ = ["accounts", "clients", "launch", "kill", "notify", "call", "SpawnlineError"]


class SpawnlineError(Exception):
    """Spawnline answered with an error (bad input, unknown account, API off)."""


def _token():
    token = os.environ.get("SPAWNLINE_TOKEN")
    if token:
        return token
    path = os.path.join(os.path.dirname(os.path.abspath(__file__)), "..", "spawnline-control.token")
    try:
        with open(path, encoding="utf-8") as f:
            return f.read().strip()
    except OSError:
        raise SpawnlineError("no SPAWNLINE_TOKEN and no spawnline-control.token: start the script from Spawnline") from None


PORT = os.environ.get("SPAWNLINE_PORT", "7964")
TOKEN = _token()


def call(route, **params):
    """GET http://localhost:PORT/<route>?<params> and return the decoded JSON."""
    query = urllib.parse.urlencode({k: v for k, v in params.items() if v not in (None, "")})
    url = f"http://localhost:{PORT}/{route}" + (f"?{query}" if query else "")
    request = urllib.request.Request(url, headers={"X-Spawnline-Token": TOKEN})
    try:
        with urllib.request.urlopen(request, timeout=30) as response:
            return json.loads(response.read().decode("utf-8"))
    except urllib.error.HTTPError as e:
        try:
            message = json.loads(e.read().decode("utf-8")).get("error", str(e))
        except ValueError:
            message = str(e)
        raise SpawnlineError(f"{route}: {message}") from None


def _names(value):
    if value is None:
        return None
    return value if isinstance(value, str) else ",".join(value)


def accounts():
    """Saved accounts: username, userId, alias, group, status, selected, ..."""
    return call("accounts")


def clients():
    """Running Roblox clients: pid, account (None if not started by Spawnline), userId, placeId, jobId,
    startTime, hasWindow, responding (None without a window), lastDisconnect (None or the log line)."""
    return call("clients")


def launch(accounts, place=None, job=None, link=None, saved=None):
    """Join accounts (a name or a list) through Spawnline's saved-account launch.
    place: place id. job: a server (job) id. link: a private server link or roblox.com/share link.
    saved=True: like the Join button, each account's saved place/JobID wins; place (or the main window's
    Place ID) is used for accounts without one. Left out (None): True when no place, job or link is given."""
    flag = None if saved is None else ("true" if saved else "false")
    return call("launch", accounts=_names(accounts), place=place, job=job, link=link, saved=flag)


def kill(accounts=None, pid=None):
    """Close the Roblox clients of these accounts (a name or a list), or one client by pid."""
    return call("kill", accounts=_names(accounts), pid=pid)


def notify(text):
    """Show a message in Spawnline (tray balloon and Spawnline's log)."""
    return call("notify", text=text)
