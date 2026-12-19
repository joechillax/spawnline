# Auto Rejoin

Spawnline has no game rules built in. You write a small Python script that decides when to
rejoin and what to do, and Spawnline runs it.

## Turn it on

1. Install Python 3 from python.org.
2. In Spawnline, open Settings > Auto Rejoin and turn on **Auto Rejoin** (or click Auto Rejoin: OFF in the main window).
3. Edit one of the examples in this folder, or add your own `.py` file here.
4. Turn the script on in the list. "Run now" starts it once; "Log" shows what it prints.

Spawnline starts each script that is on as a child process. When you close Spawnline, it
closes the scripts too, including after a Spawnline crash. If a script crashes, Spawnline can
restart it a limited number of times per hour. You set the limit in Settings.

## What scripts can and cannot do

Scripts only talk to Spawnline's local API (`localhost`, with a token). They can list
accounts and clients, launch saved accounts, close Roblox clients and show a message.
They never get passwords or cookies, and they never log in. Spawnline launches accounts
the same way as its Join button. Nothing is injected into Roblox: Spawnline only starts and
closes Roblox and reads Roblox's own log files.

## Write a script

```python
import time
import spawnline as sl   # spawnline.py in this folder

while True:
    for c in sl.clients():
        if c["account"] == "MyAlt" and c["lastDisconnect"]:
            sl.kill(accounts=["MyAlt"])
            time.sleep(3)
            sl.launch(["MyAlt"], place=c["placeId"])
            sl.notify("MyAlt rejoined")
    time.sleep(10)
```

Print lines with `print(...)`: they show up in the script's log in Spawnline. Always add a
startup grace period, a cooldown and a limit per hour, as the examples do. Otherwise a broken
game can make your script rejoin in a loop.

## API

`spawnline.py` wraps these calls. Each one is `GET http://localhost:<SPAWNLINE_PORT>/<route>`
with the header `X-Spawnline-Token: <SPAWNLINE_TOKEN>`, and the answer is JSON. On a bad request
the status is 500 with `{"error": "..."}`, and `spawnline.py` raises `SpawnlineError`.

| Python | Route | Answer |
|---|---|---|
| `accounts()` | `accounts` | List of saved accounts: `username`, `userId`, `alias`, `group`, `status`, `selected`, `lastUsed` |
| `clients()` | `clients` | List of running Roblox clients: `pid`, `account` (null if Spawnline did not start it), `userId`, `placeId`, `jobId`, `startTime` (UTC), `hasWindow`, `responding` (null without a window), `lastDisconnect` (the last disconnect or kick line of the Roblox log since its last join, "Left the game (back on the Roblox home screen)" after a leave, or null), `inGame` (false after leaving a game: the Roblox app keeps running on its home screen; null before the log is found), window `x`, `y`, `width`, `height`, `minimized` |
| `launch(accounts, place=, job=, link=, saved=)` | `launch?accounts=a,b&place=&job=&link=&saved=` | `{"launching": [...], "missing": [...], "noPlace": [...], "saved": true/false}`. Launches go one after the other, like Join. `link` is a private server link (`...?privateServerLinkCode=...`) or a `roblox.com/share` link. See "Where launch sends an account" below. |
| `kill(accounts=)` or `kill(pid=)` | `kill?accounts=a,b` or `kill?pid=123` | `{"killed": [pids], "missing": [...]}`. Closes only Roblox clients. |
| `notify(text)` | `notify?text=` | Shows the text as a Spawnline tray message and writes it to Spawnline's log. |

### Where launch sends an account

- `launch(["MyAlt"])` with no place, job or link: `saved` is true. Each account goes to its own saved place and JobID (the account's Saved Place ID / Job ID in Spawnline), the same as the Join button. An account without a saved place uses the Place ID in Spawnline's main window. If there is none, the account is not launched and is listed in `noPlace`.
- `launch(["MyAlt"], place=123)` or with `job=` or `link=`: `saved` is false. Every account goes to the place, server or link you give. Saved places are ignored.
- `launch(["MyAlt"], place=123, saved=True)`: saved places and JobIDs still win. `place` is used only for accounts without a saved place, like typing it in the main window and pressing Join.
- `saved=False` with no place, job or link is an error (`place missing`).

Environment: `SPAWNLINE_PORT` and `SPAWNLINE_TOKEN`. If you run a script yourself, outside
Spawnline, `spawnline.py` reads the token from `spawnline-control.token` next to
`Spawnline.exe`. Spawnline must be open with Auto Rejoin (or Claude control) on.

Spawnline rewrites `spawnline.py` and this README when it updates. Your own scripts and
your edits to the examples stay as they are.
