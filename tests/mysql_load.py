"""Start a disposable local MySQL instance and exercise the DuChat API under contention."""
import argparse
from concurrent.futures import ThreadPoolExecutor
from contextlib import contextmanager
import os
from pathlib import Path
import secrets
import socket
import subprocess
import tempfile
import threading
import time
import smoke


@contextmanager
def mysql(root, binary):
    password = secrets.token_hex(24)
    with socket.socket() as listener:
        listener.bind(("127.0.0.1", 0))
        port = listener.getsockname()[1]
    init = root / "init.sql"
    init.write_text(f"ALTER USER 'root'@'localhost' IDENTIFIED BY '{password}';\n"
                    "CREATE DATABASE loadtest CHARACTER SET utf8mb4;\n"
                    f"CREATE USER 'duchat'@'127.0.0.1' IDENTIFIED BY '{password}';\n"
                    "GRANT ALL ON loadtest.* TO 'duchat'@'127.0.0.1';\n")
    server = [str(binary / "mysqld"), "--no-defaults", "--console", "--datadir=" + str(root / "mysql"),
              "--basedir=" + str(binary.parent)]
    subprocess.run(server + ["--initialize-insecure"], check=True, cwd=root)
    proc = subprocess.Popen(server + ["--mysqlx=OFF", "--bind-address=127.0.0.1", f"--port={port}",
                            "--init-file=" + str(init)], cwd=root)
    env = dict(os.environ, MYSQL_PWD=password)
    args = ["--no-defaults", "-h127.0.0.1", f"-P{port}", "-uroot"]
    def sql(query):
        return subprocess.check_output([str(binary / "mysql"), *args, "-BN", "-e", query],
                                       env=env, stderr=subprocess.PIPE, text=True).strip()
    ready = False
    try:
        for _ in range(100):
            if proc.poll() is not None:
                raise RuntimeError("MySQL failed to start")
            try:
                print("MySQL", sql("SELECT VERSION()"), flush=True)
                ready = True
                break
            except subprocess.CalledProcessError:
                time.sleep(.2)
        if not ready:
            raise TimeoutError("MySQL startup")
        yield f"Server=127.0.0.1;Port={port};User ID=duchat;Password={password};Database=loadtest", sql
    finally:
        if proc.poll() is None:
            if ready:
                subprocess.run([str(binary / "mysqladmin"), *args, "shutdown"], env=env)
            if proc.poll() is None and not ready:
                proc.terminate()
            proc.wait(timeout=30)


def load(url, invite, clients, rounds, sql):
    users = []
    for i in range(clients):
        call = smoke.client(url)
        credentials = dict(name=f"load{i}", password=secrets.token_hex(15))
        call("/register", dict(credentials, invite=invite))
        call("/login", credentials)
        users.append(call)
    path = "/rooms/" + users[0]("/rooms", dict(type="group", title="Load test",
                         members=[f"load{i}" for i in range(1, clients)]))["id"]
    start = threading.Barrier(clients + 1)
    def worker(user):
        samples, seqs = [], []
        start.wait()
        def request(kind, route, data=None):
            then = time.perf_counter()
            result = user(path + route, data)
            samples.append((kind, (time.perf_counter() - then) * 1000))
            return result
        for i in range(rounds):
            payload = smoke.message("并发消息 " + str(i))
            sent = request("write", "/messages", payload)["sequence"]
            seqs.append(sent)
            if i % 10 == 0:
                assert request("retry", "/messages", payload)["sequence"] == sent
            if i % 2 == 0:
                rows = request("history", "/messages")
                assert rows[-1]["sequence"] >= sent
            else:
                delta = request("sync", "/changes?after=" + str(max(0, sent - 2)))
                assert delta["cursor"] >= sent
        return samples, seqs
    with ThreadPoolExecutor(clients) as pool:
        jobs = [pool.submit(worker, user) for user in users]
        before = time.perf_counter()
        start.wait()
        results = [j.result() for j in jobs]
        elapsed = time.perf_counter() - before
    samples = [s for row, _ in results for s in row]
    expected = clients * rounds
    assert sorted(n for _, numbers in results for n in numbers) == list(range(1, expected + 1))
    assert sql("SELECT COUNT(*) FROM loadtest.chat_messages") == str(expected)
    assert sql("SELECT COUNT(*) FROM loadtest.chat_events") == str(expected)
    print(f"{clients} clients, {expected} messages, {len(samples)} requests in {elapsed:.2f}s, "
          f"{len(samples)/elapsed:.1f} req/s, no gaps or duplicates")
    for kind in ("write", "retry", "history", "sync"):
        times = sorted(t for k, t in samples if k == kind)
        if times:
            print(kind, len(times), " ".join(f"p{p}={times[(len(times)*p-1)//100]:.1f}ms" for p in (50, 95, 99)))
    print(sql("SHOW GLOBAL STATUS WHERE Variable_name IN ('Innodb_row_lock_waits','Max_used_connections')"))
    print("deadlocks", sql("SELECT COUNT FROM information_schema.innodb_metrics WHERE NAME='lock_deadlocks'"))
    return path, credentials


if __name__ == "__main__":
    parser = argparse.ArgumentParser()
    parser.add_argument("--bin", type=Path, required=True, help="MySQL 8.4 bin directory")
    parser.add_argument("--clients", type=int, default=16)
    parser.add_argument("--rounds", type=int, default=100)
    parser.add_argument("--server", type=Path, default=smoke.SERVER)
    parser.add_argument("--web", type=Path, default=smoke.CLIENT)
    args = parser.parse_args()
    if not 2 <= args.clients <= 31 or args.rounds < 1:
        parser.error("Use 2–31 clients in one room and at least one round")
    smoke.SERVER, smoke.CLIENT = args.server.resolve(), args.web.resolve()
    invite = secrets.token_hex(24)
    with tempfile.TemporaryDirectory(dir=smoke.ROOT / "data") as tmp:
        root = Path(tmp)
        with mysql(root, args.bin.resolve()) as (connection, query):
            settings = dict(ChatDatabase__Provider="MySql", ConnectionStrings__Chat=connection)
            with smoke.server(root, invite, **settings) as url:
                room, credentials = load(url, invite, args.clients, args.rounds, query)
            if args.clients * args.rounds > 4096:
                with smoke.server(root, invite, **settings) as url:
                    user = smoke.client(url)
                    user("/login", credentials)
                    for _ in range(30):
                        if query("SELECT COUNT(*) FROM loadtest.chat_events") == "4096":
                            break
                        time.sleep(.2)
                    else:
                        raise AssertionError("event compaction failed")
                    page = user(room + "/changes?after=0")
                    assert page["reset"] and len(page["messages"]) == 50
                    assert query("SELECT COUNT(*) FROM loadtest.chat_messages") == str(args.clients * args.rounds)
                    print("PASS restart, 4096 events, history preserved, stale cursor reset")
