"""Exercise cache upgrade confirmation on a disposable browser profile."""
import os
import secrets
import subprocess
import tempfile
from pathlib import Path
from smoke import ROOT, server, client


def run():
    invite, password = secrets.token_hex(24), secrets.token_hex(16)
    with tempfile.TemporaryDirectory() as data, server(Path(data), invite) as url:
        a = client(url)
        a("/register", dict(name="storage", password=password, invite=invite), 204)
        subprocess.run(["node", str(ROOT / "tests/storage_ui.cjs")], check=True, cwd=ROOT,
                       env=dict(os.environ, TEST_URL=url, TEST_PASSWORD=password))


if __name__ == "__main__":
    run()
