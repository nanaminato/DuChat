"""End-to-end test against a fresh local SQLite database. Build Web and Server first."""
import contextlib
import http.cookiejar
import json
import os
from pathlib import Path
import secrets
import socket
import sqlite3
import subprocess
import tempfile
import time
from urllib.error import HTTPError, URLError
from urllib.request import build_opener, HTTPCookieProcessor, ProxyHandler, Request
from uuid import uuid4


ROOT = Path(__file__).resolve().parents[1]
SERVER = ROOT / "src/DuChat.Server/bin/Debug/net10.0/DuChat.Server.dll"
CLIENT = ROOT / "src/DuChat.Web/dist/duchat-web/browser"


@contextlib.contextmanager
def server(directory, invite):
    with socket.socket() as listener:
        listener.bind(("127.0.0.1", 0))
        url = f"http://127.0.0.1:{listener.getsockname()[1]}"
    env = {k: v for k, v in os.environ.items() if not k.lower().startswith("chat")}
    env.update(Chat__Url=url, Chat__Invite=invite, Chat__Keys=str(directory / "keys"),
               Chat__Client=str(CLIENT), ChatDatabase__Provider="Sqlite",
               ConnectionStrings__Chat=f"Data Source={directory / 'chat.db'}",
               Logging__LogLevel__Default="Error")
    with subprocess.Popen(["dotnet", str(SERVER)], env=env, cwd=directory) as process:
        try:
            for _ in range(150):
                if process.poll() is not None:
                    raise RuntimeError("Server exited at startup")
                try:
                    with build_opener(ProxyHandler({})).open(url + "/chat", timeout=2) as page:
                        assert b"DuChat" in page.read()
                    break
                except URLError:
                    time.sleep(.1)
            else:
                raise TimeoutError("Server failed to start")
            yield url
        finally:
            if process.poll() is None:
                process.terminate()
                process.wait(timeout=10)


def client(url):
    browser = build_opener(ProxyHandler({}), HTTPCookieProcessor(http.cookiejar.CookieJar()))

    def call(path, data=None, status=None, mime="application/json", method=None):
        body = data if isinstance(data, bytes) or data is None else json.dumps(data).encode()
        request = Request(url + "/api/chat" + path, body,
                          {"X-DuChat": "1", "Content-Type": mime}, method=method)
        try:
            response = browser.open(request, timeout=10)
        except HTTPError as error:
            response = error
        with response:
            raw = response.read()
            if status is not None:
                assert response.status == status, (path, response.status, raw[:200])
            else:
                assert 200 <= response.status < 300, (path, response.status, raw[:200])
            return json.loads(raw) if raw and response.headers.get_content_type() == "application/json" else raw

    return call


def message(text, **fields):
    return dict(clientId=str(uuid4()), text=text, **fields)


def run(directory):
    invite, password = secrets.token_hex(24), secrets.token_hex(16)
    with server(directory, invite) as url:
        alice, bob, carol = [client(url) for _ in range(3)]
        alice("/rooms", status=401)
        for name, user in zip(("alice", "bob", "carol"), (alice, bob, carol)):
            credentials = dict(name=name, password=password)
            user("/register", dict(credentials, invite=invite), 204)
            assert user("/login", credentials)["name"] == name
        alice("/friends", dict(username="bob"))
        peer = bob("/friends")[0]
        assert peer["state"] == "incoming"
        bob(f"/friends/{peer['id']}/respond", dict(accepted=True))
        assert alice("/friends")[0]["state"] == "friend"
        direct = alice("/rooms", dict(type="direct", members=["bob"]))["id"]
        path = f"/rooms/{direct}/messages"
        post = message("hello")
        assert alice(path, post)["sequence"] == alice(path, post)["sequence"] == 1
        alice(path, dict(post, text="different"), 409)
        assert bob("/rooms")[0]["unread"] == 1
        carol(path, status=404)
        carol(path, message("denied"), 404)
        bob(f"/rooms/{direct}/read", dict(sequence=1), 204)
        assert bob("/rooms")[0]["unread"] == 0
        bob(path, message("reply", replyTo=1))
        assert alice(path)[1]["replyTo"] == 1
        alice(path + "/1/edit", dict(text="updated"))
        assert bob("/search?q=updated")[0]["edited"]
        saved = bob("/saved", {})["id"]
        copied = bob(f"/rooms/{saved}/forward", dict(roomId=direct, sequence=1, clientId=str(uuid4())))
        assert copied["forwardedFrom"] == "alice" and copied["text"] == "updated"
        upload = (b'--test\r\nContent-Disposition: form-data; name="file"; filename="demo.txt"\r\n'
                  b'Content-Type: text/plain\r\n\r\ncontents\r\n--test--\r\n')
        file = alice("/attachments", upload, mime="multipart/form-data; boundary=test")
        entry = alice(path, message("", attachmentId=file["id"]))
        download = f"{path}/{entry['sequence']}/attachment"
        assert bob(download) == b"contents"
        carol(download, status=404)
        bob(path + "/2/delete", {})
        assert alice(path)[1]["deleted"]
        group = alice("/rooms", dict(type="group", title="Group", members=["bob"]))["id"]
        members = alice(f"/rooms/{group}/members")
        assert {m["name"] for m in members if m["owner"]} == {"alice"}
        topic = alice(f"/rooms/{group}/topics", dict(title="Topic"))["id"]
        bob(f"/rooms/{topic}/messages", message("topic"))
        assert alice(f"/rooms/{topic}/messages")[0]["sender"] == "bob"
        channel = alice("/channels", dict(title="News"))["id"]
        bob(f"/channels/{channel}/subscription", dict(subscribed=True))
        news = f"/rooms/{channel}/messages"
        bob(news, message("denied"), 403)
        alice(f"/channels/{channel}/discussion", dict(groupId=group), method="PUT")
        alice(news, message("news"))
        thread = f"/channels/{channel}/posts/1/comments"
        root = bob(thread)["rootSequence"]
        bob(f"/rooms/{group}/messages", message("comment", replyTo=root))
        assert alice(thread)["messages"][-1]["text"] == "comment"
        bob("/logout", {})
        bob(path, status=401)
    with server(directory, invite) as url:
        user = client(url)
        user("/login", dict(name="alice", password=password))
        assert user(path)[0]["text"] == "updated"
    with contextlib.closing(sqlite3.connect(directory / "chat.db")) as db:
        assert db.execute("PRAGMA integrity_check").fetchone() == ("ok",)
        assert not db.execute("PRAGMA foreign_key_check").fetchall()
    print("PASS accounts, friends, permissions, messaging, files, groups, topics, channels, comments and restart")


if __name__ == "__main__":
    with tempfile.TemporaryDirectory(prefix="duchat-") as folder:
        run(Path(folder))
