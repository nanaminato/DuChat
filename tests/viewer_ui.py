"""End-to-end test for the shared viewer with a photo, an animated GIF and a silent video."""
import os
from pathlib import Path
import secrets
import subprocess
import tempfile

from smoke import ROOT, client, server


def run():
    password, invite = secrets.token_hex(16), secrets.token_hex(24)
    with tempfile.TemporaryDirectory() as tmp, server(Path(tmp), invite) as url:
        a, b = client(url), client(url)
        for name, who in (("alex", a), ("viewer", b)):
            credentials = dict(name=name, password=password)
            who("/register", dict(credentials, invite=invite), 204)
            who("/login", credentials)
        a("/friends", dict(username="viewer"))
        b("/friends/" + a("/me")["id"] + "/respond", dict(accepted=True))
        room = a("/rooms", dict(type="direct", members=["viewer"]))["id"]
        subprocess.run(["node", str(ROOT / "tests/viewer_ui.cjs")], check=True, cwd=ROOT,
                       env=dict(os.environ, TEST_URL=url, TEST_PASSWORD=password, TEST_ROOM=room))
        assert len(a(f"/rooms/{room}/messages")) == 3


if __name__ == "__main__":
    run()
