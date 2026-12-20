"""Run the published Uno client in Chrome, using an isolated copy of the real server."""
import base64
import os
import secrets
import subprocess
import tempfile
from pathlib import Path

from smoke import ROOT, client, message, server


def main():
    invite, password = secrets.token_hex(24), secrets.token_hex(12)
    with tempfile.TemporaryDirectory() as data, server(Path(data), invite) as url:
        sender = client(url)
        for name in ("sender", "receiver"):
            sender("/register", dict(name=name, password=password, invite=invite), 204)
        sender("/login", dict(name="sender", password=password))
        room = sender("/rooms", dict(type="direct", members=["receiver"]))["id"]
        path = f"/rooms/{room}/messages"
        sender(path, message("first"))
        # A saved room with content must not displace the first actual dialog.
        receiver = client(url)
        receiver("/login", dict(name="receiver", password=password))
        saved = receiver("/saved", {})["id"]
        receiver(f"/rooms/{saved}/messages", message("private note"))
        receiver(f"/rooms/{saved}/preference", dict(key="pinned", value=True))
        subprocess.run(["node", str(ROOT / "tests/web_ui.cjs")], check=True, cwd=ROOT,
                       env=dict(os.environ, TEST_URL=url, TEST_PASSWORD=password, TEST_ROOM=room, TEST_SAVED=saved))
        assert [m["text"] for m in sender(path)] == ["first", "实时推送", "只发一次"]
        assert receiver(f"/rooms/{saved}/messages")[0]["text"] == "private note"
        # Use a separate account for the fixed-size, three-message context menu fixture.
        preview, other = client(url), client(url)
        for name, account in (("preview", preview), ("hana", other)):
            credentials = dict(name=name, password=password)
            account("/register", dict(credentials, invite=invite), 204)
            account("/login", credentials)
        preview("/friends", dict(username="hana"))
        other("/friends/" + other("/friends")[0]["id"] + "/respond", dict(accepted=True))
        preview("/rooms", dict(type="group", title="Group", members=["hana"]))
        preview("/channels", dict(title="News", description="Weekly news"))
        dest = preview("/saved", {})["id"]
        dialog = preview("/rooms", dict(type="direct", members=["hana"]))["id"]
        history = f"/rooms/{dialog}/messages"
        for account, content in [(other, "明天几点出发？"), (preview, "九点，在咖啡馆门口见。"), (other, "好，明天见！")]:
            account(history, message(content))
        preview(f"/rooms/{dialog}/read", dict(sequence=3), 204)  # Stable geometry for the context menu fixture.
        subprocess.run(["node", str(ROOT / "tests/message_actions.cjs")], check=True, cwd=ROOT,
                       env=dict(os.environ, TEST_URL=url, TEST_PASSWORD=password, TEST_ROOM=dialog, TEST_SAVED=dest))
        assert other(history)[2]["reactions"] == [dict(symbol="👍", count=1, mine=False)]
        assert other(history)[3]["attachment"]["mime"] == "audio/wav"
        assert next(r for r in other("/rooms") if r["id"] == dialog)["lastVoice"]
        print("PASS voice cancel, preview, single upload, inline playback and save response integrity")
        copied = preview(f"/rooms/{dest}/messages")
        assert [entry["savedSequence"] for entry in copied] == [1, 3]
        assert preview("/saved/sources") == [dict(roomId=dialog, count=2)]
        preview(f"/rooms/{dialog}/read", dict(sequence=4), 204)
        for i in range(54):
            other(history, message(f"Unread {i + 1}"))
        pixel = base64.b64decode("iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAQAAAC1HAwCAAAAC0lEQVR42mNk+A8AAQUBAScY42YAAAAASUVORK5CYII=")
        upload = (b'--test\r\nContent-Disposition: form-data; name="file"; filename="pixel.png"\r\n'
                  b'Content-Type: image/png\r\n\r\n' + pixel + b'\r\n--test--\r\n')
        for _ in range(2):
            photo = other("/attachments", upload, mime="multipart/form-data; boundary=test")
            other(history, message("", attachmentId=photo["id"]))
        subprocess.run(["node", str(ROOT / "tests/dialog_tools.cjs")], check=True, cwd=ROOT,
                       env=dict(os.environ, TEST_URL=url, TEST_PASSWORD=password, TEST_ROOM=dialog, TEST_SAVED=dest))
        assert next(r for r in preview("/rooms") if r["id"] == dialog)["read"] == 4
        subprocess.run(["node", str(ROOT / "tests/settings_ui.cjs")], check=True, cwd=ROOT,
                       env=dict(os.environ, TEST_URL=url, TEST_PASSWORD=password))
        other("/settings/profile", dict(displayName="Hana", bio="Hiking"))
        other("/settings/privacy", dict(groupInvites=True, shareBio=True))
        other("/settings/avatar", upload, mime="multipart/form-data; boundary=test")
        other(history, message("https://example.org/hike"))
        subprocess.run(["node", str(ROOT / "tests/profile_ui.cjs")], check=True, cwd=ROOT,
                       env=dict(os.environ, TEST_URL=url, TEST_PASSWORD=password, TEST_ROOM=dialog))
        assert not next(r for r in preview("/rooms") if r["id"] == dialog)["muted"]
        print("PASS profile photo, media counts, notification switch, tabs and mobile groups in common")
        visitor = client(url)
        visitor("/register", dict(name="visitor", password=password, invite=invite), 204)
        visitor("/login", dict(name="visitor", password=password))
        visitor("/friends", dict(username="sender"))
        sender("/friends/" + sender("/friends")[0]["id"] + "/respond", dict(accepted=True))
        subprocess.run(["node", str(ROOT / "tests/contact_ui.cjs")], check=True, cwd=ROOT,
                       env=dict(os.environ, TEST_URL=url, TEST_PASSWORD=password))
        direct = [r for r in visitor("/rooms") if r["type"] == "direct"]
        assert sorted((r["avatarName"], r["latest"]) for r in direct) == [("receiver", 1), ("sender", 0)]
        subprocess.run(["node", str(ROOT / "tests/spaces_ui.cjs")], check=True, cwd=ROOT,
                       env=dict(os.environ, TEST_URL=url, TEST_PASSWORD=password))
        channels = {row["title"]: row for row in visitor("/channels")}
        assert channels["News"]["subscribed"] and channels["新频道"]["description"] == "每周更新"
        print("PASS channel preview, explicit subscription, cancellation and channel description")
        print("PASS global username lookup, first direct message, mobile contacts and group selection")
        print("PASS stable drawer and settings overlays, notifications, media preferences and narrow settings")
        print("PASS first unread page, global and mobile scoped media, photo navigation, file drop and explicit send")
        print("PASS context reactions, ordered multi-forward, saved sources, resizable sidebar")
        print("PASS hidden saved room, menu access, mobile back, Uno login, read receipt, typing start/stop, realtime, lost response and idempotent retry")


if __name__ == "__main__":
    main()
