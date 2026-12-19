"""If any account of a party crashes, freezes or is disconnected, close the whole party and
launch everyone together into one private server.

Edit the settings below, then turn this script on in Spawnline > Settings > Auto Rejoin.
A party member without Roblox open, or one that left the game, counts too: turn Auto Rejoin off
before you close or leave the party yourself.
"""
import time

import spawnline as sl

PARTY = ["MyAlt1", "MyAlt2", "MyAlt3"]   # Spawnline account names
LINK = ""            # private server link: https://www.roblox.com/games/<id>/...?privateServerLinkCode=...  or a roblox.com/share link
STARTUP_GRACE = 60   # seconds after the script starts before it acts
COOLDOWN = 180       # seconds between two party rejoins
MAX_PER_HOUR = 4     # party rejoins per hour, then it stops trying
FROZEN_AFTER = 60    # seconds a window may not respond before it counts as frozen
CHECK_EVERY = 10     # seconds between checks


def log(message):
    print(time.strftime("%H:%M:%S"), message, flush=True)


seen = set()   # party members that had a client at some point
hung = {}      # account -> since when its window has not responded
rejoins = []   # times of party rejoins
last = 0.0
gave_up = False


def problem(now):
    by_account = {}
    for c in sl.clients():
        if c["account"]:
            by_account.setdefault(c["account"], c)
    for name in PARTY:
        c = by_account.get(name)
        if c is None:
            return f"{name}'s client is gone" if name in seen else f"{name} has no Roblox open"
        seen.add(name)
        if c["lastDisconnect"]:
            return f"{name} was disconnected ({c['lastDisconnect']})"
        if c["responding"] is False:
            hung.setdefault(name, now)
            if now - hung[name] >= FROZEN_AFTER:
                return f"{name} froze"
        else:
            hung.pop(name, None)
    return None


def tick(started):
    global last, gave_up, rejoins
    now = time.time()
    why = problem(now)
    if not why or now - started < STARTUP_GRACE or now - last < COOLDOWN:
        return
    rejoins = [t for t in rejoins if now - t < 3600]
    if len(rejoins) >= MAX_PER_HOUR:
        if not gave_up:
            gave_up = True
            log(f"{why}, but the party was rejoined {MAX_PER_HOUR} times this hour. Not trying again for now.")
            sl.notify("Party: gave up rejoining for now")
        return
    log(f"{why}. Closing the party and rejoining together.")
    sl.kill(accounts=PARTY)
    time.sleep(5)  # let Roblox let go of the accounts
    result = sl.launch(PARTY, link=LINK)
    if result.get("missing"):
        log(f"Not saved in Spawnline: {', '.join(result['missing'])}")
    sl.notify(f"{why}. Party rejoining.")
    last, gave_up = now, False
    hung.clear()
    rejoins.append(now)


def main():
    if not LINK:
        log("Set LINK at the top of rejoin_party.py to your private server link first.")
        return
    started = time.time()
    log(f"Watching party: {', '.join(PARTY)}")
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
