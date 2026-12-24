"""Storage v2, crash recovery and synchronization on an isolated server."""
import hashlib
import secrets
import sqlite3
import tempfile
from contextlib import closing
from pathlib import Path
from uuid import uuid4

from smoke import client, message, server

PART = 512 * 1024


def run(root):
    invite, password = secrets.token_hex(20), secrets.token_hex(16)
    payload = secrets.token_bytes(11 * PART + 327)
    spec = dict(name="demo.bin", size=len(payload))
    token = str(uuid4())
    upload = "/uploads/" + token

    def part(account, path, offset, status=200, corrupt=False):
        data = payload[offset:offset + PART]
        digest = hashlib.sha256(data).hexdigest()
        return account(f"{path}?offset={offset}", data, status, "application/octet-stream", "PUT",
                       headers={"X-Part-SHA256": "0" * 64 if corrupt else digest})

    def login(url, name):
        who = client(url)
        who("/login", dict(name=name, password=password))
        return who

    with server(root, invite) as url:
        for name in ("first", "second"):
            client(url)("/register", dict(name=name, password=password, invite=invite), 204)
        a, b = login(url, "first"), login(url, "second")
        assert a("/me")["storageVersion"] == 2
        room = a("/saved", {})["id"]
        base = "/rooms/" + room
        messages = base + "/messages"
        changes = base + "/changes"
        assert a(changes)["reset"]
        b(changes, status=404)
        a(upload, dict(name="../outside", size=10), 400)
        a(upload, dict(name="zero", size=0), 400)
        a(upload, dict(name="big", size=2**31 + 1), 400)
        assert a(upload, spec)["received"] == 0
        b(upload, spec, 404)
        part(b, upload, 0, 404)
        part(a, upload, 0, 400, True)
        assert part(a, upload, 0)["received"] == PART
        part(a, upload, 0, 409)
        a(upload, dict(name="different", size=len(payload)), 409)

    with server(root, invite) as url:
        a, b = login(url, "first"), login(url, "second")
        assert a(upload, spec)["received"] == PART
        for start in range(PART, len(payload), PART):
            state = part(a, upload, start)
        assert state == a(upload, spec) == dict(complete=True, received=len(payload))
        b(upload, spec, 409)
        duplicate = "/uploads/" + str(uuid4())
        a(duplicate, spec)
        for start in range(0, len(payload), PART):
            part(a, duplicate, start)
        objects = [f for f in (root / "storage/objects").rglob("*") if f.is_file()]
        assert len(objects) == 1 and objects[0].name == hashlib.sha256(payload).hexdigest()
        assert not list((root / "storage/temporary").iterdir())
        post = message("original", attachmentId=token)
        a(messages, post)
        a(messages, post)
        path = messages + "/1/attachment?download=false"
        b(path, status=404)
        assert a(path, headers={"Range": "bytes=23-123"}, status=206) == payload[23:124]
        assert a(path, headers={"Range": f"bytes={PART}-"}, status=206) == payload[PART:]
        a(path, headers={"Range": f"bytes={len(payload)}-"}, status=416)
        cursor = a(changes)["cursor"]
        for i in range(103):
            a(messages, message(str(i)))
        delta = a(changes + "?after=" + str(cursor))
        assert delta["more"] and len(delta["messages"]) == 100
        rest = a(changes + "?after=" + str(delta["cursor"]))
        assert not rest["more"] and len(rest["messages"]) == 3
        a(messages + "/1/edit", dict(text="edited"))
        a(messages + "/1/reaction", dict(symbol="👍"), method="PUT")
        a(messages + "/2/delete", {})
        edits = a(changes + "?after=" + str(rest["cursor"]))
        old, tombstone = edits["messages"]
        assert old["text"] == "edited" and old["reactions"][0]["mine"]
        assert tombstone["deleted"] and not tombstone["text"]
        assert not a(changes + "?after=" + str(edits["cursor"]))["messages"]
        assert len(a(changes + "?after=99999999")["messages"]) == 50
        a(base + "/history", dict(through=5, both=False, remove=False))
        assert all(m["sequence"] > 5 for m in a(changes + "?after=0")["messages"])
        a(path, status=404)
        a(messages, message("reply", replyTo=33))

    # Simulate the old schema. Only the legacy column may trigger the reset.
    with closing(sqlite3.connect(root / "chat.db")) as db, db:
        db.execute("DROP INDEX IF EXISTS ix_chat_attachments_object_key")
        db.execute("ALTER TABLE chat_attachments DROP COLUMN object_key")
        db.execute("ALTER TABLE chat_attachments ADD COLUMN content MEDIUMBLOB NOT NULL DEFAULT X'01'")
    with server(root, invite) as url:
        a = login(url, "first")
        assert a(messages) == [] and a(changes)["cursor"] == 0
        assert a("/saved", {})["id"] == room
        a(messages, message("survives"))
    with server(root, invite) as url:
        assert login(url, "first")(messages)[0]["text"] == "survives"
    with closing(sqlite3.connect(root / "chat.db")) as db:
        assert not db.execute("PRAGMA foreign_key_check").fetchall()
        assert "content" not in {r[1] for r in db.execute("PRAGMA table_info(chat_attachments)")}
    print("PASS storage migration, multi-page sync, ranges, permissions, deduplication and restart recovery")


if __name__ == "__main__":
    with tempfile.TemporaryDirectory() as folder:
        run(Path(folder))
