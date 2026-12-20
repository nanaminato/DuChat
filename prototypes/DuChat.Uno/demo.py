"""Disposable, loopback-only DuChat backend for the Uno client. No production credentials."""
import contextlib
import functools
import http.client
import http.server
import json
import os
from pathlib import Path
import secrets
import sqlite3
import subprocess
import tempfile
import time
import uuid

ROOT = Path(__file__).resolve().parents[2]
SERVER = ROOT / "src/DuChat.Server/bin/Debug/net10.0/DuChat.Server.dll"
SITE = ROOT / "data/uno-proof/site-final/wwwroot"
HOST = "127.0.0.1"
API_PORT = 5296
PORT = 5297
ROOM = "周末放映室"


class User:
    def __init__(self, name, invite, password):
        credentials = dict(name=name, password=password)
        self.cookie = ""
        self.call("/register", dict(credentials, invite=invite))
        self.call("/login", credentials)

    def call(self, path, payload=None):
        conn = http.client.HTTPConnection(HOST, API_PORT, timeout=10)
        with contextlib.closing(conn):
            conn.request("POST" if payload is not None else "GET", "/api/chat" + path,
                         json.dumps(payload) if payload is not None else None,
                         {"Content-Type": "application/json", "X-DuChat": "1", "Cookie": self.cookie})
            response = conn.getresponse()
            raw = response.read()
            if response.status >= 300:
                raise RuntimeError((path, response.status, raw[:160]))
            if response.getheader("Set-Cookie"):
                self.cookie = response.getheader("Set-Cookie").split(";")[0]
            return json.loads(raw) if raw else None

    def send(self, room, text):
        return self.call(f"/rooms/{room}/messages", dict(clientId=str(uuid.uuid4()), text=text))


def seed(invite, password, db):
    me, lin, yu = (User(name, invite, password) for name in ("demo", "lin", "xyu"))
    def group(title):
        return me.call("/rooms", dict(type="group", members=["lin", "xyu"], title=title))["id"]

    archive = group("旧时光")
    with contextlib.closing(sqlite3.connect(db)) as con, con:
        sender = con.execute("SELECT id FROM chat_accounts WHERE name='xyu'").fetchone()[0]
        con.executemany("""INSERT INTO chat_messages(room_id,seq,sender_id,client_id,body,sent_at)
            VALUES(?,?,?,?,?,datetime('now','-1 day'))""",
            ((archive, i, sender, str(uuid.uuid4()), f"第 {i} 条  ·  " +
              ("翻到去年夏天的照片，海边还是那个样子。" if i % 3 else "山路旁边开满了花。" * 4))
             for i in range(1, 10001)))
        con.execute("UPDATE chat_rooms SET latest=10000 WHERE id=?", (archive,))
    for title, preview in [
        ("周六骑行队", "集合点改在东门。"), ("拾光读书会", "这周读到第三章。"),
        ("沿途风景", "日落前的光线最柔和。"), ("产品设计组", "新版图标已经更新好了"),
        ("咖啡研究所", "试了新到的豆子，带一点果香。")]:
        lin.send(group(title), preview)
    room = group(ROOM)
    for sender, text in [
        (lin, "周六去海边看露天电影，怎么样？"),
        (me, "好呀，还是上次那片草坪吗？"),
        (yu, "对，就在灯塔旁边。给你们看看海报。"),
        (yu, "海风放映计划 / 周六 19:30"),
        (lin, "我带野餐垫和小音箱。"),
        (me, "那我准备柠檬汽水，六点半见！")]:
        sender.send(room, text)
    return room


class Demo(http.server.SimpleHTTPRequestHandler):
    extensions_map = {**http.server.SimpleHTTPRequestHandler.extensions_map,
                      ".wasm": "application/wasm", ".mjs": "text/javascript", ".js": "text/javascript"}

    def log_message(self, fmt, *args):
        if args and str(args[0]).startswith("POST "):
            print(fmt % args, flush=True)

    def send_head(self):
        path = Path(self.translate_path(self.path))
        if path.is_file():
            accepted = self.headers.get("Accept-Encoding", "")
            for extension, coding in [(".br", "br"), (".gz", "gzip")]:
                encoded = Path(str(path) + extension)
                if coding in accepted and encoded.is_file() and encoded.stat().st_mtime >= path.stat().st_mtime:
                    self.send_response(200)
                    self.send_header("Content-Type", self.guess_type(str(path)))
                    self.send_header("Content-Length", str(encoded.stat().st_size))
                    self.send_header("Content-Encoding", coding)
                    self.send_header("Vary", "Accept-Encoding")
                    self.end_headers()
                    return encoded.open("rb")
        return super().send_head()

    def do_POST(self):
        self.proxy(True)

    def do_GET(self):
        if self.path.startswith("/api/chat/"):
            self.proxy(False)
        else:
            super().do_GET()

    def proxy(self, post):
        if self.headers.get("Host") != f"{HOST}:{PORT}" or self.headers.get("X-DuChat") != "1":
            self.send_error(403)
            return
        path = self.path
        length = int(self.headers.get("Content-Length", 0))
        if length > 65536:
            self.send_error(413)
            return
        body = self.rfile.read(length) if post else None
        if post and path == "/probe-login":
            path = "/api/chat/login"
            body = json.dumps(dict(name="demo", password=self.server.demo_password)).encode()
        elif not path.startswith("/api/chat/rooms"):
            self.send_error(404)
            return
        with contextlib.closing(http.client.HTTPConnection(HOST, API_PORT, timeout=10)) as conn:
            conn.request(self.command, path, body, {"X-DuChat": "1", "Content-Type": "application/json",
                                                   "Cookie": self.headers.get("Cookie", "")})
            response = conn.getresponse()
            raw = response.read()
            self.send_response(response.status)
            for header in ("Set-Cookie", "Content-Type"):
                if response.getheader(header):
                    self.send_header(header, response.getheader(header))
            self.send_header("Cache-Control", "no-store")
            self.send_header("Content-Length", str(len(raw)))
            self.end_headers()
            self.wfile.write(raw)


def main(folder):
    invite, password = secrets.token_hex(24), secrets.token_hex(20)
    db = folder / "demo.db"
    env = {k: v for k, v in os.environ.items() if not k.lower().startswith("chat")}
    env.update(Chat__Url=f"http://{HOST}:{API_PORT}", Chat__Invite=invite, Chat__Keys=str(folder / "keys"),
               Chat__Client=str(SITE), ChatDatabase__Provider="Sqlite",
               ConnectionStrings__Chat=f"Data Source={db}", Logging__LogLevel__Default="Error")
    if not SERVER.is_file() or not (SITE / "index.html").is_file():
        raise RuntimeError("Build DuChat.Server and publish the WebAssembly app first.")
    with http.server.ThreadingHTTPServer((HOST, PORT), functools.partial(Demo, directory=str(SITE))) as httpd:
        with subprocess.Popen(["dotnet", str(SERVER)], cwd=folder, env=env) as process:
            try:
                for _ in range(100):
                    if process.poll() is not None:
                        raise RuntimeError("DuChat server stopped")
                    if db.exists():
                        try:
                            with contextlib.closing(http.client.HTTPConnection(HOST, API_PORT, timeout=1)) as conn:
                                conn.request("GET", "/api/chat/me")
                                if conn.getresponse().status == 401:
                                    break
                        except OSError:
                            pass
                    time.sleep(.1)
                else:
                    raise TimeoutError("DuChat startup timed out")
                room = seed(invite, password, db)
                httpd.demo_password = password
                print(f"Ready http://{HOST}:{PORT}/  room={room}", flush=True)
                stop = ROOT / "data/uno-proof" / f"stop-{os.getpid()}"
                httpd.timeout = .5
                while not stop.exists() and process.poll() is None:
                    httpd.handle_request()
                stop.unlink(missing_ok=True)
            finally:
                process.terminate()
                process.wait(timeout=10)


if __name__ == "__main__":
    with tempfile.TemporaryDirectory(prefix="duchat-uno-") as directory:
        main(Path(directory))
