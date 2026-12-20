"""Loopback-only integration test using two isolated accounts and synthetic camera devices."""
import os
from pathlib import Path
import secrets
import subprocess
import tempfile
from smoke import ROOT, server, client, message


def run():
    password, invite = secrets.token_hex(16), secrets.token_hex(24)
    with tempfile.TemporaryDirectory() as tmp, server(Path(tmp), invite) as url:
        a, b = client(url), client(url)
        for name, who in (("first", a), ("second", b)):
            who("/register", dict(name=name, password=password, invite=invite), 204)
            who("/login", dict(name=name, password=password))
        a("/friends", dict(username="second"))
        b("/friends/" + a("/me")["id"] + "/respond", dict(accepted=True))
        b("/settings/privacy", dict(sharePresence=True, allowCalls=True))
        room = a("/rooms", dict(type="direct", members=["second"]))["id"]
        a("/rooms/" + room + "/messages", message("Hello"))
        subprocess.run(["node", str(ROOT / "tests/live_ui.cjs")], check=True, cwd=ROOT,
                       env=dict(os.environ, TEST_URL=url, TEST_PASSWORD=password, TEST_ROOM=room))
        assert a("/rooms")[0]["lastSeen"] and not a("/rooms")[0]["online"]


if __name__ == "__main__":
    run()
