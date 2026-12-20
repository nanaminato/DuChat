"""Standard mode integrations, on disposable accounts and an isolated SQLite database."""
import base64
from contextlib import closing
import secrets
import sqlite3
import tempfile
from pathlib import Path
from uuid import uuid4
from smoke import client, server, message


def run():
    invite, password = secrets.token_hex(20), secrets.token_hex(14)
    with tempfile.TemporaryDirectory() as data:
        root = Path(data)
        with server(root, invite) as url:
            a, b, c = [client(url) for _ in range(3)]
            for name, who in [('one', a), ('two', b), ('three', c)]:
                who('/register', dict(name=name, password=password, invite=invite), 204)
                who('/login', dict(name=name, password=password))
            me = a('/me')
            assert me['extendedChat']
            a('/accounts/keep', {})
            switch = '/accounts/' + me['id'] + '/switch'
            c(switch, {}, 404)
            a('/login', dict(name='three', password=password))
            a(switch, {})
            assert a('/me')['name'] == 'one'
            a('/friends', dict(username='two'))
            b('/friends/' + me['id'] + '/respond', dict(accepted=True))
            room = a('/rooms', dict(type='direct', members=['two']))['id']
            path = f'/rooms/{room}'
            messages = path + '/messages'
            def get(who):
                return next(r for r in who('/rooms') if r['id'] == room)
            a(path + '/preference', dict(key='muted', value=True, minutes=60))
            assert get(a)['muted'] and get(a)['muteUntil'] and not get(b)['muted']
            a(path + '/preference', dict(key='muted', value=True, minutes=-2), 400)
            with closing(sqlite3.connect(root / 'chat.db')) as db, db:
                db.execute("UPDATE chat_members SET mute_until='2020-01-01' WHERE room_id=?", (room,))
                db.execute("UPDATE chat_accounts SET last_seen='2022-01-01 00:00:00' WHERE name='one'")
            assert not get(a)['muted'] and not get(b).get('lastSeen')
            a('/settings/privacy', dict(sharePresence=True))
            assert get(b)['lastSeen'].startswith('2022')
            c(path + '/call', dict(video=False), 404)
            a(path + '/call', dict(video=True), 404)  # no active SignalR recipient
            raw = b'\0\0\0\x18ftypisom\0\0\0\0isommp42'
            form = (b'--test\r\nContent-Disposition: form-data; name="file"; filename="test.mp4"\r\n'
                    b'Content-Type: application/octet-stream\r\n\r\n' + raw + b'\r\n--test--\r\n')
            file = a('/attachments', form, mime='multipart/form-data; boundary=test')
            assert file['mime'] == 'video/mp4'
            post = message('oldmarker', attachmentId=file['id'])
            a(messages, post)
            assert get(b)['latest'] == 1 and b(path + '/info')['video'] == 1
            assert b('/search?q=&kind=video') and not b('/search?q=&kind=files')
            assert b(messages + '/1/attachment') == raw
            c(messages + '/1/play', {}, 404)
            grant = b(messages + '/1/play', {})
            assert b('/live/play', grant) == raw
            b('/live/play', grant, 404)
            saved = b('/saved', {})['id']
            b(f'/rooms/{saved}/forward', dict(roomId=room, sequence=1, clientId=str(uuid4())))
            a(messages, message('newmarker'))
            c(path + '/history', dict(through=1, both=True, remove=True), 404)
            a(path + '/history', dict(through=3, both=True, remove=True), 404)
            b(path + '/history', dict(through=1, both=False, remove=True))
            assert len(a(messages)) == 2 and [m['text'] for m in b(messages)] == ['newmarker']
            assert not get(b)['removed'] and b(path + '/info')['video'] == 0
            assert not b('/search?q=oldmarker&room=' + room)
            b(messages + '/1/attachment', status=404)
            b(messages + '/1/play', {}, 404)
            assert b(f'/rooms/{saved}/messages/1/attachment') == raw
            b(path + '/history', dict(through=2, both=True, remove=True))
            assert get(a)['removed'] and not a(messages) and not b(messages)
            a(messages, post, 409)
            a(messages, message('after'))
            assert not get(b)['removed'] and b(messages)[0]['sequence'] == 3
            group = a('/rooms', dict(type='group', title='group', members=['two']))['id']
            a(f'/rooms/{group}/history', dict(through=0, both=True, remove=True), 404)
            image = 'iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAQAAAC1HAwCAAAAC0lEQVR42mNk+A8AAQUBAScY42YAAAAASUVORK5CYII='
            b(f'/rooms/{group}/avatar', dict(picture=image), 404, method='PUT')
            a(f'/rooms/{group}/avatar', dict(picture=image), method='PUT')
            assert b(f'/rooms/{group}/avatar') == base64.b64decode(image)
            a(f'/rooms/{group}/avatar', dict(picture=None), method='PUT')
            b(f'/rooms/{group}/avatar', status=404)
            for i in range(3):
                a('/channels', dict(title='Travel ' + str(i)))
            assert b('/channels?q=travel&offset=2&limit=1')[0]['title'] == 'Travel 2'
            assert not b('/channels?q=not_here')
            assert not a('/channels?discover=true')
            with closing(sqlite3.connect(root / 'chat.db')) as db, db:
                db.executemany("INSERT INTO chat_rooms(id,type,title,owner_id) VALUES(?,'channel',?,?)",
                               [(str(uuid4()), f"Page {n:03d}", me["id"]) for n in range(205)])
            assert b('/channels?q=Page&offset=200&limit=40&discover=true')[-1]['title'] == 'Page 204'
            a('/settings/blocks', dict(username='two', blocked=True))
            assert not get(b).get('lastSeen')
            a('/logout', {})
            a(switch, {}, 404)
            with closing(sqlite3.connect(root / 'chat.db')) as db, db:
                db.execute("UPDATE chat_attachments SET mime='application/octet-stream'")
                db.execute("DELETE FROM chat_upgrades WHERE name='video-v1'")
        with server(root, invite) as url:
            b = client(url)
            b('/login', dict(name='two', password=password))
            assert b('/search?q=&kind=video')[0]['roomId'] == saved
            assert [m['text'] for m in b(messages)] == ['after']
    print('PASS account isolation, mute expiry, presence privacy, video upgrade, history boundaries and directory')


if __name__ == '__main__':
    run()
