"""Run the published Uno client in Chrome, using an isolated copy of the real server."""
import os
import secrets
import subprocess
import tempfile
from pathlib import Path

from smoke import ROOT, client, message, server


def main():
    invite, password = secrets.token_hex(24), secrets.token_hex(12)
    with tempfile.TemporaryDirectory() as data, server(Path(data), invite) as url:
        sender = client(url)
        for name in ("sender", "receiver"):
            sender("/register", dict(name=name, password=password, invite=invite), 204)
        sender("/login", dict(name="sender", password=password))
        room = sender("/rooms", dict(type="direct", members=["receiver"]))["id"]
        path = f"/rooms/{room}/messages"
        sender(path, message("first"))
        subprocess.run(["node", str(ROOT / "tests/web_ui.cjs")], check=True, cwd=ROOT,
                       env=dict(os.environ, TEST_URL=url, TEST_PASSWORD=password, TEST_ROOM=room))
        assert [m["text"] for m in sender(path)] == ["first", "实时推送", "只发一次"]
        print("PASS Uno login, read receipt, realtime, lost response and idempotent retry")


if __name__ == "__main__":
    main()
