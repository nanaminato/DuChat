"""Run the separate DuChat device test build against a disposable server over adb reverse."""
import argparse
from contextlib import contextmanager, nullcontext
from hashlib import sha256
from http.client import HTTPConnection
from http.server import BaseHTTPRequestHandler, ThreadingHTTPServer
from pathlib import Path
import re
import secrets
import subprocess
import tempfile
import threading
import time
from urllib.parse import urlsplit
from uuid import uuid4
import smoke
from media_storage import encoder

PACKAGE = "dev.duchat.transfercheck"


@contextmanager
def throttle(port):
    """Cap the Android viewer's HTTP requests at 1 MiB/s and observe actual byte ranges."""
    ranges = []
    class Relay(BaseHTTPRequestHandler):
        def log_message(self, *args):
            pass

        def do_GET(self):
            origin = HTTPConnection("127.0.0.1", port, timeout=60)
            try:
                origin.request(self.command, self.path, self.rfile.read(int(self.headers.get("Content-Length", 0))),
                               dict(self.headers))
                response = origin.getresponse()
                self.send_response(response.status)
                for key, value in response.getheaders():
                    if key.lower() not in ("transfer-encoding", "connection"):
                        self.send_header(key, value)
                self.end_headers()
                slow = "/attachment?converted=true" in self.path
                if slow:
                    item = [response.status, response.getheader("Content-Range"), 0]
                    ranges.append(item)
                while data := response.read(32768):
                    if slow:
                        time.sleep(1 / 32)
                        item[2] += len(data)
                    self.wfile.write(data)
            except (ConnectionResetError, ConnectionAbortedError, BrokenPipeError):
                pass
            finally:
                origin.close()
        do_POST = do_GET

    with ThreadingHTTPServer(("127.0.0.1", 0), Relay) as proxy:
        threading.Thread(target=proxy.serve_forever, daemon=True).start()
        try:
            yield proxy.server_port
        finally:
            proxy.shutdown()
    print("video ranges", ranges)
    assert ranges[0][2] < int(ranges[0][1].split("/")[-1])
    assert any(status == 206 and int(header.split()[1].split("-")[0]) > 1024**2 for status, header, _ in ranges)


def adb(*args):
    return subprocess.check_output(["adb", *args], text=True, encoding="utf8", errors="replace").strip()


def stage(activity, name, **params):
    adb("shell", "am", "force-stop", PACKAGE)
    args = ["shell", "am", "start", "-n", activity, "--es", "stage", name]
    for key, value in params.items():
        args += ["--es", key, str(value)]
    adb(*args)
    time.sleep(1)
    pid = adb("shell", "pidof", PACKAGE)
    assert pid, "test app not running"
    start = time.monotonic()
    seen = 0
    while time.monotonic() - start < 3600:
        lines = adb("logcat", "-d", "--pid=" + pid, "-v", "raw", "DuTransfer:I", "*:S").splitlines()
        for line in lines[seen:]:
            print(round(time.monotonic() - start, 1), line, flush=True)
        seen = len(lines)
        if "PASS " + name in lines:
            return "\n".join(lines)
        if any("FAIL " in line for line in lines):
            raise RuntimeError("device test failed")
        time.sleep(2)
        if adb("shell", "pidof", PACKAGE) != pid:
            raise RuntimeError("device process restarted")
    raise TimeoutError(name)


def run(root, size, video):
    assert adb("shell", "getprop", "ro.kernel.qemu") != "1"
    print(adb("shell", "getprop", "ro.product.model"), "Android", adb("shell", "getprop", "ro.build.version.release"))
    invite, pw = secrets.token_hex(24), secrets.token_hex(16)
    with smoke.server(root, invite, Chat__FFmpeg=str(encoder())) as url:
        account = smoke.client(url)
        credentials = dict(name="mobileqa", password=pw)
        account("/register", dict(credentials, invite=invite))
        account("/login", credentials)
        room = account("/saved", {})["id"]
        port = urlsplit(url).port
        with throttle(port) if video else nullcontext(port) as relay:
            check(relay, room, pw, account, root, size, video)


def check(port, room, pw, account, root, size, video):
    activity = adb("shell", "cmd", "package", "resolve-activity", "--brief", "--user", "0", PACKAGE).splitlines()[-1]
    assert activity.startswith(PACKAGE + "/"), activity
    local = "tcp:" + str(port)
    adb("reverse", "--no-rebind", local, local)
    try:
        params = dict(pw=pw, room=room, port=port, upload=uuid4(), size=size)
        if video:
            clip = root / "movie.mp4"
            subprocess.run([str(encoder()), "-loglevel", "error", "-f", "lavfi", "-i",
                            "testsrc2=size=1280x720:rate=24", "-t", "26", "-c:v", "mpeg4",
                            "-q:v", "4", "-an", str(clip)], check=True)
            data = clip.read_bytes()
            key = str(params["upload"])
            account("/uploads/" + key, dict(name=clip.name, size=len(data)))
            for pos in range(0, len(data), 524288):
                block = data[pos:pos+524288]
                account(f"/uploads/{key}?offset={pos}", block, method="PUT", mime="application/octet-stream",
                        headers={"X-Part-SHA256":sha256(block).hexdigest()})
            account(f"/rooms/{room}/messages", smoke.message("", attachmentId=key))
            result = stage(activity, "video", **params)
            assert "converted True" in result
            return
        print("file size", size)
        first = stage(activity, "first", **params)
        second = stage(activity, "second", **params)
        third = stage(activity, "third", **params)
        assert 0 < int(re.search(r"upload offset (\d+)", second)[1]) < size
        assert 0 < int(re.search(r"download offset (\d+)", third)[1]) < size
        digest = re.search(r"source ([A-F0-9]{64})", first)[1]
        assert digest == re.search(r"result ([A-F0-9]{64})", third)[1]
        assert next((root / "storage/objects").rglob(digest.lower())).stat().st_size == size
        print("PASS device restart and SHA-256", digest)
    finally:
        adb("shell", "am", "force-stop", PACKAGE)
        adb("reverse", "--remove", local)


if __name__ == "__main__":
    parser = argparse.ArgumentParser()
    parser.add_argument("--server", type=Path, default=smoke.SERVER)
    parser.add_argument("--web", type=Path, default=smoke.CLIENT)
    parser.add_argument("--mib", type=int, default=512)
    parser.add_argument("--video", action="store_true")
    options = parser.parse_args()
    smoke.SERVER, smoke.CLIENT = options.server.resolve(), options.web.resolve()
    with tempfile.TemporaryDirectory(dir=smoke.ROOT / "data") as tmp:
        run(Path(tmp), options.mib * 1024**2, options.video)
