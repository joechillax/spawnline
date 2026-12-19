"""Live tests of the Auto Rejoin Scripts API routes against a running Spawnline.

Only safe calls: nothing launches or closes a real client (unknown accounts and a non-Roblox pid
are used to check that launch and kill refuse). Run: python src/tests/test_script_api.py [Spawnline folder]
"""
import json
import os
import sys
import unittest
import urllib.error
import urllib.parse
import urllib.request

FOLDER = sys.argv.pop(1) if len(sys.argv) > 1 else r"G:\Spawnline"
TOKEN = open(os.path.join(FOLDER, "spawnline-control.token"), encoding="utf-8").read().strip()
BASE = "http://localhost:7964/"


def get(route, token=TOKEN, **params):
    url = BASE + route + ("?" + urllib.parse.urlencode(params) if params else "")
    req = urllib.request.Request(url, headers={"X-Spawnline-Token": token})
    try:
        with urllib.request.urlopen(req, timeout=30) as r:
            return r.status, json.loads(r.read().decode("utf-8"))
    except urllib.error.HTTPError as e:
        return e.code, json.loads(e.read().decode("utf-8"))


class ScriptApi(unittest.TestCase):
    def test_bad_token_is_refused(self):
        code, body = get("accounts", token="wrong")
        self.assertEqual(code, 401)
        self.assertEqual(body["error"], "bad token")

    def test_accounts_shape(self):
        code, body = get("accounts")
        self.assertEqual(code, 200)
        self.assertIsInstance(body, list)
        for a in body:
            for key in ("username", "userId", "alias", "group", "selected"):
                self.assertIn(key, a)

    def test_clients_shape(self):
        code, body = get("clients")
        self.assertEqual(code, 200)
        self.assertIsInstance(body, list)
        for c in body:
            for key in ("pid", "account", "userId", "placeId", "jobId", "startTime", "responding", "hasWindow", "lastDisconnect"):
                self.assertIn(key, c)
            self.assertIsInstance(c["pid"], int)

    def test_launch_needs_accounts(self):
        code, body = get("launch", place="1")
        self.assertEqual(code, 500)
        self.assertIn("accounts missing", body["error"])

    def test_launch_needs_place_or_link_when_not_saved(self):
        code, body = get("launch", accounts="nobody", saved="false")
        self.assertEqual(code, 500)
        self.assertIn("place missing", body["error"])

    def test_launch_without_place_uses_saved_mode(self):
        # no place/job/link: saved mode, so it gets past the place check to the account check
        code, body = get("launch", accounts="spawnline-test-no-such-account")
        self.assertEqual(code, 500)
        self.assertIn("no saved account", body["error"])

    def test_launch_rejects_bad_saved_flag(self):
        code, body = get("launch", accounts="nobody", saved="maybe")
        self.assertEqual(code, 500)
        self.assertIn("saved must be true or false", body["error"])

    def test_launch_rejects_plain_game_link(self):
        code, body = get("launch", accounts="nobody", link="https://www.roblox.com/games/1/x")
        self.assertEqual(code, 500)
        self.assertIn("link must be", body["error"])

    def test_launch_unknown_account_starts_nothing(self):
        code, body = get("launch", accounts="spawnline-test-no-such-account", place="1")
        self.assertEqual(code, 500)
        self.assertIn("no saved account", body["error"])

    def test_kill_needs_target(self):
        code, body = get("kill")
        self.assertEqual(code, 500)
        self.assertIn("accounts or pid missing", body["error"])

    def test_kill_refuses_other_programs(self):
        code, body = get("kill", pid=str(os.getpid()))  # this Python process is not a Roblox client
        self.assertEqual(code, 500)
        self.assertIn("not a running Roblox client", body["error"])
        self.assertTrue(os.getpid())  # still alive

    def test_kill_unknown_account_kills_nothing(self):
        code, body = get("kill", accounts="spawnline-test-no-such-account")
        self.assertEqual(code, 200)
        self.assertEqual(body["killed"], [])
        self.assertEqual(body["missing"], ["spawnline-test-no-such-account"])

    def test_notify(self):
        code, body = get("notify", text="Spawnline API test")
        self.assertEqual(code, 200)
        self.assertEqual(body["shown"], "Spawnline API test")
        code, body = get("notify")
        self.assertEqual(code, 500)

    def test_helper_module(self):
        sys.path.insert(0, os.path.join(FOLDER, "rejoin-scripts"))
        os.environ["SPAWNLINE_TOKEN"] = TOKEN
        import spawnline
        self.assertIsInstance(spawnline.accounts(), list)
        self.assertIsInstance(spawnline.clients(), list)
        with self.assertRaises(spawnline.SpawnlineError):
            spawnline.launch(["spawnline-test-no-such-account"], place=1)
        with self.assertRaises(spawnline.SpawnlineError) as e:
            spawnline.launch(["spawnline-test-no-such-account"], saved=False)
        self.assertIn("place missing", str(e.exception))


if __name__ == "__main__":
    unittest.main(verbosity=1)
