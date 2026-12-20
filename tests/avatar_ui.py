"""Exercise avatar selection with a temporary account and a real Uno web build."""
import os
from pathlib import Path
import secrets
import subprocess
import tempfile

from smoke import ROOT, client, server


def run():
    password, invite = secrets.token_hex(16), secrets.token_hex(24)
    with tempfile.TemporaryDirectory() as tmp, server(Path(tmp), invite) as url:
        account = client(url)
        account("/register", dict(name="avatarqa", password=password, invite=invite), 204)
        subprocess.run(["node", str(ROOT / "tests/avatar_ui.cjs")], check=True, cwd=ROOT,
                       env=dict(os.environ, TEST_URL=url, TEST_PASSWORD=password))


if __name__ == "__main__":
    run()
