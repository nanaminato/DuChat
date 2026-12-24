// Skia draws the UI to a canvas. These coordinates refer to the fixed logical viewport below.
// Assertions check requests and server state, including a deliberately lost response.
const { chromium } = require('playwright');
const assert = require('node:assert/strict');
const { TEST_URL: origin, TEST_PASSWORD: password, TEST_ROOM: room } = process.env;

async function test(browser) {
  assert.equal(new URL(origin).hostname, '127.0.0.1');
  const page = await browser.newPage({
    viewport: { width: 1152, height: 760 }, locale: 'zh-CN', serviceWorkers: 'block'
  });
  const errors = [];
  page.on('pageerror', e => errors.push(e.message));
  const api = origin + '/api/chat/';
  const messages = api + 'rooms/' + room + '/messages';
  const response = (url, method = 'GET', timeout = 15000) =>
    page.waitForResponse(r => r.url() === url && r.request().method() === method, { timeout });
  async function enter(x, y, text) {
    await page.mouse.click(x, y);
    await page.waitForTimeout(220);
    await page.keyboard.insertText(text);
    await page.waitForTimeout(220);
  }
  try {
    const unauthenticated = response(api + 'me', 'GET', 45000);
    await page.goto(origin + '/chat');
    assert.equal((await unauthenticated).status(), 401);
    await page.waitForTimeout(900);
    // Verify every language on the login page. Refresh to check device-local restoration.
    async function choose(x, y) {
      await page.mouse.click(x, y);
      await page.waitForTimeout(380);
    }
    async function preferences() {
      return page.evaluate(async () => {
        const db = await new Promise((resolve, reject) => {
          const request = indexedDB.open('duchat-client');
          request.onsuccess = () => resolve(request.result);
          request.onerror = () => reject(request.error);
        });
        const read = db.transaction('state').objectStore('state').get('preferences');
        return new Promise((resolve, reject) => {
          read.onsuccess = () => { db.close(); resolve(JSON.parse(read.result)); };
          read.onerror = () => reject(read.error);
        });
      });
    }
    await choose(490, 562);
    for (const [y, id] of [[220, 'zh-TW'], [276, 'en'], [331, 'ja'], [163, 'zh-CN'], [390, 'es']]) {
      await choose(870, y);
      assert.equal((await preferences()).locale, id);
    }
    await choose(944, 445);
    await choose(1065, 243);
    await choose(987, 338);
    const returning = response(api + 'me', 'GET', 45000);
    await page.reload();
    await returning;
    await page.waitForTimeout(950);
    const saved = await preferences();
    assert.equal(saved.mode, 'dark');
    assert.equal(saved.theme, 'iris');
    assert.equal(saved.locale, 'es');
    await enter(500, 347, 'receiver');
    await enter(500, 404, password);
    // Change appearance with both sign-in fields filled. A successful login checks retention.
    await choose(705, 562);
    await choose(930, 338);
    await choose(1121, 31);
    assert.equal((await preferences()).theme, 'pine');
    const socket = page.waitForEvent('websocket', ws => ws.url().endsWith('/hubs/chat'));
    await page.mouse.click(570, 459);
    await socket;
    await page.waitForTimeout(950);
    // A pinned saved room must remain accessible from the drawer only.
    await choose(26, 26);
    const savedHistory = response(api + 'rooms/' + process.env.TEST_SAVED + '/changes');
    await choose(110, 377);
    assert.equal((await (await savedHistory).json()).messages[0].text, 'private note');
    const read = response(api + 'rooms/' + room + '/read', 'POST');
    await page.mouse.click(130, 83);
    assert.equal((await read).status(), 204);
    await page.waitForTimeout(600);

    // The same open dialog becomes a single chat page on phones. Return to
    // the list, reopen the room and ensure the active conversation survives resizing.
    await page.setViewportSize({ width: 375, height: 760 });
    await page.waitForTimeout(500);
    await choose(22, 27);
    const changes = messages.replace('/messages', '/changes?after=');
    const mobileHistory = page.waitForResponse(r => r.url().startsWith(changes));
    await choose(112, 89);
    assert.ok((await mobileHistory).ok());
    await page.setViewportSize({ width: 1152, height: 760 });
    await page.waitForTimeout(550);
    const peer = await browser.newContext();
    const send = (url, data) => peer.request.post(url, { data, headers: { 'X-DuChat': '1' } });
    assert.ok((await send(api + 'login', { name: 'sender', password })).ok());
    const refresh = page.waitForResponse(r => r.url().startsWith(changes), {timeout: 6500});
    assert.ok((await send(messages, { text: '实时推送', clientId: require('node:crypto').randomUUID() })).ok());
    assert.equal((await (await refresh).json()).messages.at(-1).text, '实时推送');
    await page.waitForTimeout(750);
    const receiver = await peer.newPage();
    const peerSocket = receiver.waitForEvent('websocket', ws => ws.url().endsWith('/hubs/chat'));
    const typing = [];
    peerSocket.then(ws => ws.on('framereceived', frame => {
      for (const packet of frame.payload.toString().split('\x1e').filter(Boolean)) {
        const data = JSON.parse(packet);
        if (data.target === 'typing') typing.push(data.arguments);
      }
    }));
    await receiver.goto(origin + '/chat');
    await peerSocket;
    await page.bringToFront();
    await page.waitForTimeout(850);
    const sent = [];
    await page.route(messages, async route => {
      if (route.request().method() !== 'POST') return route.continue();
      sent.push(route.request().postDataJSON().clientId);
      if (sent.length > 1) return route.continue();
      assert.ok((await route.fetch()).ok());
      await route.abort('failed');
    });
    await enter(635, 737, '只发一次');
    const retry = response(messages, 'POST', 28000);
    await page.mouse.click(1127, 737);
    assert.ok((await retry).ok());
    assert.deepEqual(typing[0], [room, 'receiver', 'start']);
    assert.deepEqual(typing.at(-1), [room, 'receiver', 'stop']);
    await receiver.close();
    assert.equal(sent.length, 2);
    assert.equal(sent[0], sent[1]);
    assert.deepEqual(errors, []);
  } catch (error) {
    await page.screenshot({ path: 'data/web-ui-failure.png' });
    throw error;
  }
}
(async () => {
  const browser = await chromium.launch({ channel: 'chrome', headless: true });
  try { await test(browser); } finally { await browser.close(); }
})().catch(error => { console.error(error); process.exitCode = 1; });
