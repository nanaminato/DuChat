"""Exercise automatic conversion, cached derivatives, Range authorization and cleanup."""
import secrets
import sqlite3
import subprocess
import tempfile
import time
from pathlib import Path
from hashlib import sha256
from media_storage import encoder
from smoke import client, message, server


def run(root):
    invite, password = secrets.token_hex(20), secrets.token_hex(16)
    ff = [str(encoder()), "-nostdin", "-v", "error", "-y"]
    def login(url, name):
        user = client(url)
        user("/login", dict(name=name, password=password))
        return user

    def upload(movie):
        data = movie.read_bytes()
        form = (b'--file\r\nContent-Disposition: form-data; name="file"; filename="movie.bin"\r\n'
                b'Content-Type: application/octet-stream\r\n\r\n' + data + b'\r\n--file--\r\n')
        key = user("/attachments", form, mime="multipart/form-data; boundary=file")["id"]
        return messages + "/" + str(user(messages, message("movie", attachmentId=key))["sequence"])

    def prepare(path):
        for _ in range(100):
            result = user(path + "/prepare", {})
            if not result["pending"]:
                return result["converted"]
            time.sleep(.2)
        raise TimeoutError(path)

    settings = dict(Chat__FFmpeg=str(encoder()))
    with server(root, invite, **settings) as url:
        for name in ("video1", "video2"):
            client(url)("/register", dict(name=name, password=password, invite=invite))
        user, other = login(url, "video1"), login(url, "video2")
        messages = "/rooms/" + user("/saved", {})["id"] + "/messages"
        for ext, codec in [("mp4", "libx264"), ("mp4", "mpeg4"), ("mov", "mpeg4"), ("mkv", "mpeg4"),
                           ("avi", "mpeg4"), ("webm", "libvpx")]:
            movie = root / ("clip." + ext)
            subprocess.run(ff + ["-f", "lavfi", "-i", "testsrc2=size=480x270:rate=24", "-f", "lavfi",
                                "-i", "anullsrc", "-t", "1", "-c:v", codec, "-c:a",
                                "libopus" if ext == "webm" else "aac", "-movflags", "+faststart", str(movie)], check=True)
            path = upload(movie)
            data = movie.read_bytes()
            key = sha256(data).hexdigest()
            output = root / "storage/videos" / key[:2] / key[2:4] / (key + ".mp4")
            if codec == "libx264":
                assert not prepare(path) and not output.exists()
                continue
            if ext == "mp4":
                for _ in range(100):
                    if output.exists():
                        break
                    time.sleep(.1)
                assert output.exists(), "upload should start conversion before first play"
            assert prepare(path), ext
            timestamp = output.stat().st_mtime_ns
            converted = output.read_bytes()
            assert converted.index(b"moov") < converted.index(b"mdat")
            assert b"avc1" in converted and b"mp4a" in converted
            subprocess.run(ff + ["-xerror", "-i", str(output), "-map", "0:v:0", "-map", "0:a:0", "-f", "null", "-"], check=True)
            assert user(path + "/attachment?download=true") == data
            assert user(path + "/thumbnail").startswith(b"\xff\xd8")
            other(path + "/prepare", {}, 404)
            other(path + "/attachment?converted=true", status=404)
            stream = "/live/stream/" + user(path + "/play?stream=true&converted=true", {})["token"]
            for source, resource in ((user, path + "/attachment?converted=true"), (client(url), stream)):
                assert source(resource, headers={"Range": "bytes=1111-2222"}, status=206) == converted[1111:2223]
            duplicate = upload(movie)
            assert prepare(duplicate) and output.stat().st_mtime_ns == timestamp
            user(path + "/delete", {})
            client(url)(stream, status=404)
            user(duplicate + "/delete", {})
            print("PASS", ext, codec, "-> H.264/AAC, faststart, original, reuse, authorization", flush=True)
        movie.write_bytes(b"\x00\x00\x00\x18ftypisom" + bytes(120))
        bad = upload(movie)
        assert not prepare(bad) and user(bad + "/attachment?download=true") == movie.read_bytes()
    with sqlite3.connect(root / "chat.db") as db:
        db.execute("UPDATE chat_attachments SET orphaned_at='2001-01-01 00:00:00'")
    db.close()
    with server(root, invite, **settings):
        for _ in range(60):
            if not list((root / "storage/videos").rglob("*.mp4")):
                break
            time.sleep(.1)
        assert not list((root / "storage/videos").rglob("*.mp4*"))
    print("PASS failed input fallback and derivative cleanup")


if __name__ == "__main__":
    with tempfile.TemporaryDirectory() as tmp:
        run(Path(tmp))
