"""End-to-end test against a fresh local SQLite database. Build Web and Server first."""
import base64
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
SERVER = ROOT / "data/server/DuChat.Server.dll"
CLIENT = ROOT / "data/web/wwwroot"


@contextlib.contextmanager
def server(directory, invite, **settings):
    with socket.socket() as listener:
        listener.bind(("127.0.0.1", 0))
        url = f"http://127.0.0.1:{listener.getsockname()[1]}"
    env = {k: v for k, v in os.environ.items() if not k.lower().startswith("chat")}
    env.update(Chat__Url=url, Chat__Invite=invite, Chat__Keys=str(directory / "keys"),
               Chat__Client=str(CLIENT), ChatDatabase__Provider="Sqlite",
               ConnectionStrings__Chat=f"Data Source={directory / 'chat.db'}",
               Logging__LogLevel__Default="Error")
    ffmpeg = next((ROOT / "data/ffmpeg-runtime/imageio_ffmpeg/binaries").glob("ffmpeg*.exe"), None)
    if os.environ.get("Chat__FFmpeg"):
        env["Chat__FFmpeg"] = os.environ["Chat__FFmpeg"]
    elif ffmpeg:
        env["Chat__FFmpeg"] = str(ffmpeg)
    env.update(settings)
    with subprocess.Popen(["dotnet", str(SERVER)], env=env, cwd=directory) as process:
        try:
            for _ in range(150):
                if process.poll() is not None:
                    raise RuntimeError("Server exited at startup")
                try:
                    with build_opener(ProxyHandler({})).open(url + "/chat", timeout=2) as page:
                        assert b"uno-bootstrap.js" in page.read()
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

    def call(path, data=None, status=None, mime="application/json", method=None, account=None, headers=None):
        body = data if isinstance(data, bytes) or data is None else json.dumps(data).encode()
        request = Request(url + "/api/chat" + path, body,
                          {"X-DuChat": "1", "Content-Type": mime}, method=method)
        for name, value in (headers or {}).items():
            request.add_header(name, value)
        if account:
            request.add_header("X-DuChat-Account", account)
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
        alice("/people?q=bob", status=401)
        compressed = Request(url + "/duchat.js", headers={"Accept-Encoding": "br"})
        with build_opener(ProxyHandler({})).open(compressed) as response:
            assert response.headers["Content-Encoding"] == "br"
            assert response.headers["Content-Type"] in ("text/javascript", "application/javascript")
        for name, user in zip(("alice", "bob", "carol"), (alice, bob, carol)):
            credentials = dict(name=name, password=password)
            user("/register", dict(credentials, invite=invite), 204)
            assert user("/login", credentials)["name"] == name
            assert user("/me")["id"] and user("/me")["name"] == name
        # A changed session cookie must never send a queued message as another user.
        alice("/saved", {}, 401, account=bob("/me")["id"])
        assert alice("/me")["peopleSearch"]
        assert alice("/people?q=%40BoB") == [dict(username="bob", displayName="bob")]
        assert not alice("/people?q=alice") and not alice("/people?q=car") and not alice("/people?q=%25")
        assert not alice("/rooms") and not bob("/rooms")
        carol("/settings/blocks", dict(username="alice", blocked=True), 204)
        assert not alice("/people?q=carol") and not carol("/people?q=alice")
        carol("/settings/blocks", dict(username="alice", blocked=False), 204)
        assert alice("/people?q=carol")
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
        assert alice("/rooms")[0]["peerRead"] == 1
        assert alice("/rooms")[0]["lastOutgoing"] and not bob("/rooms")[0]["lastOutgoing"]
        bob(f"/rooms/{direct}/preference", dict(key="markedUnread", value=True))
        assert bob("/rooms")[0]["markedUnread"] and not alice("/rooms")[0]["markedUnread"]
        bob(f"/rooms/{direct}/read", dict(sequence=1), 204)
        assert not bob("/rooms")[0]["markedUnread"]
        assert alice("/rooms")[0]["peerRead"] == 1
        alice(f"/rooms/{direct}/preference", dict(key="archived", value=True))
        bob(path, message("reply", replyTo=1))
        assert not alice("/rooms")[0]["archived"]
        assert alice(path)[1]["replyTo"] == 1
        alice(path + "/1/edit", dict(text="updated"))
        assert bob("/search?q=updated")[0]["edited"]
        reaction = path + "/1/reaction"
        carol(reaction, dict(symbol="👍"), 404, method="PUT")
        bob(reaction, dict(symbol="other"), 400, method="PUT")
        for participant in (alice, bob, bob):
            participant(reaction, dict(symbol="👍"), 204, method="PUT")
        assert alice(path)[0]["reactions"] == [dict(symbol="👍", count=2, mine=True)]
        bob(reaction, dict(symbol="❤️"), 204, method="PUT")
        assert len(alice(path)[0]["reactions"]) == 2
        bob(reaction, dict(symbol=""), 204, method="PUT")
        assert bob(path)[0]["reactions"] == [dict(symbol="👍", count=1, mine=False)]
        saved = bob("/saved", {})["id"]
        copied = bob(f"/rooms/{saved}/forward", dict(roomId=direct, sequence=1, clientId=str(uuid4())))
        assert copied["forwardedFrom"] == "alice" and copied["text"] == "updated"
        assert copied["savedFrom"] == direct and copied["savedSequence"] == 1
        assert bob("/saved/sources") == [dict(roomId=direct, count=1)]
        assert not alice("/saved/sources")
        origin = f"/search?q=&room={saved}&kind=saved&origin={direct}"
        assert bob(origin)[0]["text"] == "updated" and not alice(origin)
        forwarded = bob(f"/rooms/{direct}/forward", dict(roomId=saved, sequence=1, clientId=str(uuid4())))
        assert not forwarded.get("savedFrom") and not forwarded.get("savedSequence")
        upload = (b'--test\r\nContent-Disposition: form-data; name="file"; filename="demo.txt"\r\n'
                  b'Content-Type: text/plain\r\n\r\ncontents\r\n--test--\r\n')
        file = alice("/attachments", upload, mime="multipart/form-data; boundary=test")
        import io
        import wave
        audio = io.BytesIO()
        with wave.open(audio, "wb") as clip:
            clip.setparams((1, 2, 16000, 0, "NONE", "NONE"))
            clip.writeframes(bytes(32000))
        silent_wav = audio.getvalue()
        voice_upload = upload.replace(b"demo.txt", b"voice.wav").replace(b"contents", silent_wav)
        recording = alice("/attachments", voice_upload, mime="multipart/form-data; boundary=test")
        assert recording["mime"] == "audio/wav"
        invalid_voice = voice_upload.replace(b"WAVEfmt ", b"WAVEbad!")
        assert alice("/attachments", invalid_voice, mime="multipart/form-data; boundary=test")["mime"] == "application/octet-stream"
        for key in ("muted", "archived"):
            bob(f"/rooms/{direct}/preference", dict(key=key, value=True))
        entry = alice(path, message("", attachmentId=file["id"]))
        assert next(r for r in bob("/rooms") if r["id"] == direct)["archived"]
        for key in ("muted", "archived"):
            bob(f"/rooms/{direct}/preference", dict(key=key, value=False))
        download = f"{path}/{entry['sequence']}/attachment"
        assert bob(download) == b"contents"
        assert bob(download + "?download=false") == b"contents"
        assert bob(download + "?download=true") == b"contents"
        carol(download + "?download=false", status=404)
        assert bob(f"/search?q=&room={direct}&kind=files")[0]["attachment"]["name"] == "demo.txt"
        assert not carol(f"/search?q=&room={direct}&kind=files")
        assert not alice(f"/search?q=&room={direct}&kind=media")
        assert not bob(f"/search?q=&room={direct}&kind=links")
        clip = alice(path, message("", attachmentId=recording["id"]))
        assert bob("/search?q=&kind=voice")[0]["sequence"] == clip["sequence"]
        assert bob("/search?q=demo&kind=files")[0]["roomId"] == direct
        assert not bob("/search?q=voice&kind=files")
        assert not carol("/search?q=&kind=voice")
        info = f"/rooms/{direct}/info"
        carol(info, status=404)
        assert alice("/me")["roomInfo"]
        assert bob(info)["voice"] == 1 and bob(info)["files"] == 1 and bob(info)["links"] == 0
        assert not carol("/search?q=&kind=files")
        carol("/search?q=&kind=saved", status=400)
        bob("/settings/archive", dict(keep=True))
        bob(f"/rooms/{direct}/preference", dict(key="archived", value=True))
        silent = message("silent hello", silent=True)
        sent = alice(path, silent)
        assert sent["sequence"] == alice(path, silent)["sequence"]
        alice(path, dict(silent, silent=False), 409)
        latest = next(r for r in bob("/rooms") if r["id"] == direct)
        assert latest["archived"] and latest["lastSilent"] and bob("/settings")["archive"]["keep"]
        day = sent["sentAt"][:10]
        bounds = f"start={day}T00:00:00Z&end={day}T23:59:59.999999Z"
        assert bob(f"/search?q=silent&room={direct}&{bounds}")[0]["sequence"] == sent["sequence"]
        assert not carol(f"/search?q=&room={direct}&{bounds}")
        assert not bob(f"/search?q=&room={direct}&start=2000-01-01T00:00:00Z&end=2000-01-02T00:00:00Z")
        bob(f"/search?q=&room={direct}&start=2000-01-01T00:00:00Z", status=400)
        bob("/settings/archive", dict(keep=False))
        carol(download, status=404)
        bob(path + "/2/delete", {})
        assert alice(path)[1]["deleted"]
        bob(path + "/2/reaction", dict(symbol="👍"), 404, method="PUT")
        alice(f"/rooms/{direct}/preference", dict(key="pinned", value=True))
        assert next(r for r in alice("/rooms") if r["id"] == direct)["pinned"]
        folders = [dict(name="People", kind="direct", include=[direct], exclude=[])]
        alice("/settings/folders", folders)
        alice("/settings/profile", dict(displayName="Alice", bio="Hi"))
        alice("/settings/privacy", dict(groupInvites=False))
        config = alice("/settings")
        assert config["folders"] == folders and config["profile"]["displayName"] == "Alice"
        assert not config["privacy"]["groupInvites"]
        device = client(url)
        device("/login", dict(name="alice", password=password))
        extra = next(d for d in alice("/settings/devices") if not d["current"])
        alice("/settings/devices/revoke", dict(id=extra["id"]))
        device("/me", status=401)
        assert alice("/me")["spaceProfiles"]
        icon = "iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAQAAAC1HAwCAAAAC0lEQVR42mNk+A8AAQUBAScY42YAAAAASUVORK5CYII="
        alice("/rooms", dict(type="group", title="Invalid", members=[], picture="YWJj"), 400)
        alice("/rooms", dict(type="direct", members=["bob"], picture=icon), 400)
        group = alice("/rooms", dict(type="group", title="Group", members=["bob"], picture=icon))["id"]
        assert bob(f"/rooms/{group}/avatar") == base64.b64decode(icon)
        carol(f"/rooms/{group}/avatar", status=404)
        assert next(r for r in bob("/rooms") if r["id"] == group)["avatarVersion"]
        assert bob(info)["commonGroups"] == [group] and not bob(info)["bio"]
        assert alice(f"/rooms/{group}/info")["members"] == 2
        alice("/settings/privacy", dict(groupInvites=False, shareBio=True))
        assert bob(info)["bio"] == "Hi"
        carol("/friends/" + peer["id"], status=404, method="DELETE")
        bob("/friends/" + peer["id"], status=204, method="DELETE")
        assert not alice("/friends") and not bob(info)["bio"] and bob(path)
        alice("/friends", dict(username="bob"))
        alice("/friends/" + bob("/me")["id"], status=204, method="DELETE")
        assert not bob("/friends")
        members = alice(f"/rooms/{group}/members")
        assert {m["name"] for m in members if m["owner"]} == {"alice"}
        topic = alice(f"/rooms/{group}/topics", dict(title="Topic"))["id"]
        bob(f"/rooms/{topic}/messages", message("topic"))
        assert alice(f"/rooms/{topic}/messages")[0]["sender"] == "bob"
        members_path = f"/rooms/{group}/members"
        alice(members_path, dict(username="bob", operation="silence"))
        bob(f"/rooms/{topic}/messages", message("silenced"), 403)
        alice(members_path, dict(username="bob", operation="unsilence"))
        alice(members_path, dict(username="bob", operation="promote"))
        assert next(m for m in alice(members_path) if m["name"] == "bob")["administrator"]
        alice(members_path, dict(username="bob", operation="demote"))
        alice("/channels", dict(title="Invalid", description="a" * 256), 400)
        channel = alice("/channels", dict(title="News", description="  Daily updates  ", picture=icon))["id"]
        listed = next(c for c in carol("/channels") if c["id"] == channel)
        assert not listed["subscribed"] and listed["description"] == "Daily updates"
        assert carol(f"/rooms/{channel}/avatar") == base64.b64decode(icon)
        carol(f"/rooms/{channel}/messages", status=404)
        bob(f"/channels/{channel}/subscription", dict(subscribed=True))
        news = f"/rooms/{channel}/messages"
        bob(news, message("denied"), 403)
        alice(f"/channels/{channel}/discussion", dict(groupId=group), method="PUT")
        alice(news, message("news"))
        thread = f"/channels/{channel}/posts/1/comments"
        root = bob(thread)["rootSequence"]
        bob(f"/rooms/{group}/messages", message("comment", replyTo=root))
        assert alice(thread)["messages"][-1]["text"] == "comment"
        bob(thread + "/follow", dict(following=True), method="PUT")
        assert bob(thread)["following"]
        alice(f"/channels/{channel}/posts/1/discussion", dict(open=False), method="PUT")
        assert bob(thread)["closed"]
        bob(f"/rooms/{group}/messages", message("closed", replyTo=root), 403)
        alice(f"/channels/{channel}/posts/1/discussion", dict(open=True), method="PUT")
        delta = f"/rooms/{group}/changes"
        checkpoint = bob(delta)["cursor"]
        alice(news + "/1/edit", dict(text="updated news"))
        mirrored = bob(delta + "?after=" + str(checkpoint))
        assert [(m["sequence"], m["text"]) for m in mirrored["messages"]] == [(root, "updated news")]
        alice(news + "/1/delete", {})
        assert bob(delta + "?after=" + str(mirrored["cursor"]))["messages"][0]["deleted"]
        admin = f"/channels/{channel}/admins/bob"
        profile = f"/channels/{channel}/profile"
        update = dict(title="Weekly news", signPosts=True)
        bob(profile, update, 403, method="PUT")
        alice(admin, dict(rights=16), method="PUT")
        bob(profile, update, method="PUT")
        assert next(r for r in bob("/rooms") if r["id"] == channel)["title"] == "Weekly news"
        bob(news, message("still denied"), 403)
        assert next(c for c in bob("/channels") if c["id"] == channel)["description"] == "Daily updates"
        bob(profile, dict(update, description="Weekly bulletin"), method="PUT")
        assert next(r for r in alice("/rooms") if r["id"] == channel)["description"] == "Weekly bulletin"
        bob(profile, dict(update, description="x" * 256), 400, method="PUT")
        alice(admin, dict(rights=0), method="PUT")
        bob(profile, update, 403, method="PUT")
        link = alice(path, message("https://example.org/read"))
        assert bob(info)["links"] == 1
        alice(path + f"/{link['sequence']}/delete", {})
        assert not bob(info)["links"]
        alice("/settings/blocks", dict(username="bob", blocked=True), 204)
        assert alice(info)["blocked"] and not bob(info)["blocked"]
        assert not alice(info)["commonGroups"] and not bob(info)["commonGroups"]
        alice("/settings/blocks", dict(username="bob", blocked=False), 204)
        bob("/logout", {})
        bob(path, status=401)
    with server(directory, invite) as url:
        user = client(url)
        user("/login", dict(name="alice", password=password))
        assert user(path)[0]["text"] == "updated"
    with contextlib.closing(sqlite3.connect(directory / "chat.db")) as db:
        assert db.execute("PRAGMA integrity_check").fetchone() == ("ok",)
        assert not db.execute("PRAGMA foreign_key_check").fetchall()
    print("PASS accounts, scope, devices, folders, friends, messaging, files, moderation, channels, comments and restart")


if __name__ == "__main__":
    with tempfile.TemporaryDirectory(prefix="duchat-") as folder:
        run(Path(folder))
