"""Rejoin only the account whose Roblox client crashed, froze or was disconnected.

Edit the settings below, then turn this script on in Spawnline > Settings > Auto Rejoin.
A client you close, or a game you leave, also counts: turn Auto Rejoin off first, or leave that
account out of ACCOUNTS. Accounts in ACCOUNTS that have no Roblox open are started too.
"""
import time

import spawnline as sl

ACCOUNTS = []        # Spawnline account names to watch, e.g. ["MyAlt1", "MyAlt2"]. Empty = every account with a client open
PLACE = 0            # place to rejoin. 0 = the place the client was last in
STARTUP_GRACE = 60   # seconds after the script starts before it acts (clients may still be loading)
COOLDOWN = 90        # seconds between two rejoins of the same account
MAX_PER_HOUR = 5     # rejoins per account per hour, then it stops trying for that account
FROZEN_AFTER = 60    # seconds a window may not respond before it counts as frozen
CHECK_EVERY = 10     # seconds between checks


def log(message):
    print(time.strftime("%H:%M:%S"), message, flush=True)


state = {}  # account -> what we know about it


def problem_of(name, client, now):
    s = state.setdefault(name, {"place": None, "seen": False, "hung": None, "rejoins": [], "last": 0.0, "gave_up": False})
    if client is None:
        if s["seen"]:
            return "client is gone"
        return "has no Roblox open" if ACCOUNTS else None  # only accounts you listed are started from nothing
    s["seen"] = True
    if client["placeId"]:
        s["place"] = client["placeId"]
    if client["lastDisconnect"]:
        return "was disconnected (" + client["lastDisconnect"] + ")"
    if client["responding"] is False:
        s["hung"] = s["hung"] or now
        if now - s["hung"] >= FROZEN_AFTER:
            return f"froze for {int(now - s['hung'])} s"
    else:
        s["hung"] = None
    return None


def tick(started):
    now = time.time()
    by_account = {}
    for c in sl.clients():
        if c["account"]:
            by_account.setdefault(c["account"], c)
    watch = ACCOUNTS or sorted(set(by_account) | set(state))
    for name in watch:
        client = by_account.get(name)
        problem = problem_of(name, client, now)
        if not problem or now - started < STARTUP_GRACE:
            continue
        s = state[name]
        s["rejoins"] = [t for t in s["rejoins"] if now - t < 3600]
        if now - s["last"] < COOLDOWN:
            continue
        if len(s["rejoins"]) >= MAX_PER_HOUR:
            if not s["gave_up"]:
                s["gave_up"] = True
                log(f"{name}: {problem}, but it was rejoined {MAX_PER_HOUR} times this hour. Not trying again for now.")
                sl.notify(f"{name}: gave up rejoining for now")
            continue
        place = PLACE or s["place"]  # None: the account's saved place, like the Join button
        log(f"{name}: {problem}. Rejoining {place or 'its saved place'}.")
        if client:
            sl.kill(accounts=[name])
            time.sleep(3)  # let Roblox let go of the account before joining again
        sl.launch([name], place=place or None)
        sl.notify(f"{name} {problem}. Rejoining.")
        s.update(last=now, hung=None, gave_up=False)
        s["rejoins"].append(now)


def main():
    started = time.time()
    log(f"Watching {', '.join(ACCOUNTS) if ACCOUNTS else 'every account with a client open'}.")
    while True:
        try:
            tick(started)
        except sl.SpawnlineError as e:
            log(f"Spawnline said: {e}")
        except OSError as e:
            log(f"Spawnline not reachable: {e}")
        time.sleep(CHECK_EVERY)


if __name__ == "__main__":
    main()
