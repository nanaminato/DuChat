"""Check non-linear playback before the complete MP4 could have arrived."""
import os
import secrets
import subprocess
import tempfile
from hashlib import sha256
from pathlib import Path
from uuid import uuid4
from media_storage import encoder
from smoke import ROOT, client, message, server


def run():
    password, invite = secrets.token_hex(16), secrets.token_hex(24)
    with tempfile.TemporaryDirectory() as tmp:
        root = Path(tmp)
        video = root / "seek.mp4"
        subprocess.run([str(encoder()), "-v", "error", "-nostdin", "-f", "lavfi", "-i",
                        "testsrc2=size=1280x720:rate=24", "-t", "24", "-c:v", "libx264", "-preset", "ultrafast",
                        "-g", "24", "-an", "-movflags", "+faststart", str(video)], check=True)
        size = video.stat().st_size
        assert size > 5 * 1024**2
        with server(root, invite, Chat__FFmpeg=str(encoder())) as url:
            a = client(url)
            creds = dict(name="player", password=password)
            a("/register", dict(creds, invite=invite))
            a("/login", creds)
            room = a("/saved", {})["id"]
            key = str(uuid4())
            a("/uploads/" + key, dict(name=video.name, size=size))
            with video.open("rb") as f:
                while part := f.read(524288):
                    a(f"/uploads/{key}?offset={f.tell()-len(part)}", part, method="PUT",
                      mime="application/octet-stream", headers={"X-Part-SHA256":sha256(part).hexdigest()})
            a(f"/rooms/{room}/messages", message("", attachmentId=key))
            subprocess.run(["node", str(ROOT / "tests/stream_ui.cjs")], check=True, cwd=ROOT,
                           env=dict(os.environ, TEST_URL=url, TEST_ROOM=room, TEST_PASSWORD=password, SIZE=str(size)))


if __name__ == "__main__":
    run()
