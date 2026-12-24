"""Exercise the full 2 GiB limit with bounded memory, two service restarts and two hashes."""
from hashlib import sha256
from http.client import HTTPConnection
from pathlib import Path
from tempfile import TemporaryDirectory
from time import monotonic
from urllib.parse import urlsplit
from uuid import uuid4
import argparse
import json
import secrets
import smoke


def run(root, size):
    started = monotonic()
    part = 512 * 1024
    upload = "/uploads/" + str(uuid4())
    spec = dict(name="resume.bin", size=size)
    invite = secrets.token_hex(24)
    credentials = dict(name="transfer", password=secrets.token_hex(16))
    api = "/api/chat/"
    sent, received = sha256(), sha256()
    seed = secrets.token_bytes(32)

    def connect(url):
        conn = HTTPConnection(urlsplit(url).netloc, timeout=120)
        headers = {"Content-Type": "application/json", "X-DuChat": "1"}
        conn.request("POST", api + "login", json.dumps(credentials), headers)
        response = conn.getresponse()
        assert response.status == 200, response.read()
        response.read()
        return conn, {"X-DuChat": "1", "Cookie": response.getheader("Set-Cookie").split(";")[0]}

    def push(url, start, end):
        conn, headers = connect(url)
        conn.request("POST", api + upload[1:], json.dumps(spec), dict(headers, **{"Content-Type": "application/json"}))
        response = conn.getresponse()
        assert response.status == 200, response.read()
        assert json.loads(response.read())["received"] == start
        for pos in range(start, end, part):
            n = min(part, end - pos)
            block = sha256(seed + pos.to_bytes(8, "little")).digest()
            data = (block * ((n + 31) // 32))[:n]
            sent.update(data)
            headers["X-Part-SHA256"] = sha256(data).hexdigest()
            conn.request("PUT", api + upload[1:] + "?offset=" + str(pos), data, headers)
            response = conn.getresponse()
            assert response.status == 200, (pos, response.status, response.read()[:120])
            assert json.loads(response.read()) == dict(received=pos + n, complete=(pos + n == size))
            if (pos + n) % (256 * 1024**2) == 0:
                print("sent", pos + n, flush=True)
        conn.close()

    def pull(url, start, end):
        conn, headers = connect(url)
        while start < end:
            stop = min(end, start + 4 * 1024**2)
            headers["Range"] = f"bytes={start}-{stop-1}"
            conn.request("GET", api + path + "/messages/1/attachment?download=false", headers=headers)
            response = conn.getresponse()
            assert response.status == 206
            assert response.getheader("Content-Range") == f"bytes {start}-{stop-1}/{size}"
            count = 0
            while chunk := response.read(128 * 1024):
                received.update(chunk)
                count += len(chunk)
            assert count == stop - start
            start = stop
        conn.close()

    first = (size // part // 3) * part
    second = size // 2 + 17
    with smoke.server(root, invite) as url:
        smoke.client(url)("/register", dict(credentials, invite=invite), 204)
        push(url, 0, first)
    print("restarting after upload offset", first, flush=True)
    with smoke.server(root, invite) as url:
        push(url, first, size)
        who = smoke.client(url)
        who("/login", credentials)
        assert who(upload, spec) == dict(received=size, complete=True)
        path = "rooms/" + who("/saved", {})["id"]
        msg = who("/" + path + "/messages", smoke.message("large", attachmentId=upload.split("/")[-1]))
        assert msg["attachment"]["size"] == size
        disk = next((root / "storage/objects").rglob(sent.hexdigest()))
        assert disk.stat().st_size == size
        pull(url, 0, second)
    print("restarting after download offset", second, flush=True)
    with smoke.server(root, invite) as url:
        pull(url, second, size)
    assert received.digest() == sent.digest()
    print(f"PASS {size} bytes, {(size+part-1)//part} chunks, SHA-256 {sent.hexdigest()}, {monotonic()-started:.1f}s")


if __name__ == "__main__":
    parser = argparse.ArgumentParser()
    parser.add_argument("--mib", type=int, default=2048)
    args = parser.parse_args()
    if not 2 <= args.mib <= 2048:
        parser.error("expected 2..2048 MiB")
    with TemporaryDirectory() as folder:
        run(Path(folder), args.mib * 1024**2)
