"""Real FFmpeg thumbnail generation, streaming permissions, object GC and stale cursors."""
from contextlib import closing
from hashlib import sha256
from pathlib import Path
import os
import secrets
import shutil
import sqlite3
import subprocess
import tempfile
import time
from uuid import uuid4
from smoke import client, message, server, ROOT


def encoder():
    return os.environ.get("Chat__FFmpeg") or shutil.which("ffmpeg") or next(
        (ROOT / "data/ffmpeg-runtime/imageio_ffmpeg/binaries").glob("ffmpeg*.exe"), "ffmpeg")


def run(root):
    invite, password = secrets.token_hex(24), secrets.token_hex(16)
    tool = str(encoder())
    ff = [tool, "-v", "error", "-nostdin", "-y"]
    video, photo = root / "clip.mp4", root / "picture.png"
    subprocess.run(ff + ["-f", "lavfi", "-i", "testsrc2=size=800x450:rate=24", "-t", "2", "-an",
                         "-c:v", "libx264", "-preset", "ultrafast", "-movflags", "+faststart", str(video)], check=True)
    subprocess.run(ff + ["-i", str(video), "-frames:v", "1", str(photo)], check=True)
    data = video.read_bytes()
    settings = dict(Chat__EventLimit="50", Chat__FFmpeg=tool)

    def upload(a, path):
        form = (b'--test\r\nContent-Disposition: form-data; name="file"; filename="' + path.name.encode() +
                b'"\r\nContent-Type: application/octet-stream\r\n\r\n' + path.read_bytes() + b'\r\n--test--\r\n')
        return a("/attachments", form, mime="multipart/form-data; boundary=test")["id"]

    def login(url, name):
        a = client(url)
        a("/login", dict(name=name, password=password))
        return a

    with server(root, invite, **settings) as url:
        for name in ("anna", "brad", "chen"):
            client(url)("/register", dict(name=name, password=password, invite=invite), 204)
        a, b, other = [login(url, n) for n in ("anna", "brad", "chen")]
        room = a("/rooms", dict(type="direct", members=["brad"]))["id"]
        path = "/rooms/" + room
        msgs = path + "/messages"
        saved = "/rooms/" + b("/saved", {})["id"]
        a(msgs, message("movie", attachmentId=upload(a, video)))
        a(msgs, message("picture", attachmentId=upload(a, photo)))
        upload(a, video)
        for seq in [1, 2]:
            thumb = msgs + f"/{seq}/thumbnail"
            other(thumb, status=404)
            blob = b(thumb)
            assert blob.startswith(b"\xff\xd8\xff") and b(thumb) == blob
            tmp = root / f"thumb{seq}.jpg"
            tmp.write_bytes(blob)
            raw = subprocess.check_output(ff + ["-i", str(tmp), "-f", "rawvideo", "-pix_fmt", "rgb24", "-"])
            assert len(raw) == 480 * 270 * 3
        assert len(list((root / "storage/thumbnails").rglob("*.jpg"))) == 2
        stream = "/live/stream/" + b(msgs + "/1/play?stream=true", {})["token"]
        guest = client(url)
        for begin in (0, 17019, 129):
            assert guest(stream, headers={"Range": f"bytes={begin}-{begin+499}"}, status=206) == data[begin:begin+500]
        other(stream, method="DELETE", status=204)
        assert guest(stream, headers={"Range": "bytes=0-9"}, status=206) == data[:10]
        b(saved + "/forward", dict(roomId=room, sequence=1, clientId=str(uuid4())))
        b(path + "/history", dict(through=1, both=False, remove=False))
        guest(stream, status=404)
        b(msgs + "/1/thumbnail", status=404)
        assert a(msgs + "/1/thumbnail")
        a(msgs + "/1/delete", {})
        a(msgs + "/2/delete", {})
        for i in range(75):
            a(msgs, message(str(i)))
        for i in range(8):
            a(msgs + "/77/edit", dict(text="edit-" + str(i)))
        head = a(path + "/changes")["cursor"]

    def db():
        return closing(sqlite3.connect(root / "chat.db", timeout=5))

    def wait_for(sql, expected):
        for _ in range(70):
            with db() as conn:
                if conn.execute(sql).fetchone()[0] == expected:
                    return
            time.sleep(.1)
        raise AssertionError(sql)

    with db() as conn:
        assert conn.execute("SELECT COUNT(*) FROM chat_events WHERE room_id=? AND seq=77", (room,)).fetchone()[0] == 1
    # Simulate process loss between object rename and DB commit, plus an expired
    # partial upload. Only paths belonging to our managed layout may be removed.
    orphan_key = sha256(b"not published").hexdigest()
    directory = root / "storage/objects" / orphan_key[:2] / orphan_key[2:4]
    directory.mkdir(parents=True, exist_ok=True)
    orphan = directory / orphan_key
    unrelated = directory / "keep.txt"
    for item in (orphan, unrelated):
        item.write_bytes(b"not published")
        os.utime(item, (1000000000, 1000000000))
    unfinished = uuid4()
    partial = root / "storage/temporary" / (unfinished.hex + ".part")
    partial.write_bytes(b"abc")
    with db() as conn, conn:
        conn.execute("""INSERT INTO chat_uploads(id,owner_id,name,size,received,touched)
            SELECT ?,id,'partial',4,3,'2020-01-01 00:00:00' FROM chat_accounts WHERE name='anna'""",
                     (str(unfinished),))
    with server(root, invite, **settings) as url:
        wait_for("SELECT COUNT(*) FROM chat_attachments WHERE orphaned_at IS NOT NULL", 2)
        for _ in range(50):
            if not orphan.exists() and not partial.exists():
                break
            time.sleep(.1)
        assert not orphan.exists() and not partial.exists() and unrelated.exists()
        wait_for("SELECT COUNT(*) FROM chat_events", 51)
        a = login(url, "anna")
        reset = a(path + "/changes?after=1")
        assert reset["reset"] and len(reset["messages"]) == 50 and reset["cursor"] == head
        assert reset["messages"][-1]["text"] == "edit-7"
        assert not a(path + "/changes?after=" + str(head))["reset"]
        with db() as conn:
            floor = conn.execute("SELECT event_floor FROM chat_rooms WHERE id=?", (room,)).fetchone()[0]
        assert not a(path + "/changes?after=" + str(floor))["reset"]
    with db() as conn, conn:
        conn.execute("UPDATE chat_attachments SET orphaned_at='2020-01-01 00:00:00'")
    with server(root, invite, **settings) as url:
        wait_for("SELECT COUNT(*) FROM chat_attachments", 1)
        b = login(url, "brad")
        assert b(saved + "/messages/1/attachment") == data
        assert b(saved + "/messages/1/thumbnail")
        assert not list((root / "storage/objects").rglob(sha256(photo.read_bytes()).hexdigest()))
        assert len(list((root / "storage/thumbnails").rglob("*.jpg"))) == 1
        stream = "/live/stream/" + b(saved + "/messages/1/play?stream=true", {})["token"]
        b(stream, method="DELETE", status=204)
        client(url)(stream, status=404)
        b(saved + "/history", dict(through=1, both=False, remove=False))
    with db() as conn, conn:
        conn.execute("UPDATE chat_attachments SET orphaned_at='2020-01-01 00:00:00'")
    with server(root, invite, **settings):
        wait_for("SELECT COUNT(*) FROM chat_attachments", 0)
        assert not list((root / "storage/objects").rglob(sha256(data).hexdigest()))
        assert not list((root / "storage/thumbnails").rglob("*.jpg"))
    with db() as conn:
        assert not conn.execute("PRAGMA foreign_key_check").fetchall()
    print("PASS 480px previews, stream seek/revocation, shared references, grace period, log compaction and recovery")


if __name__ == "__main__":
    with tempfile.TemporaryDirectory() as folder:
        run(Path(folder))
