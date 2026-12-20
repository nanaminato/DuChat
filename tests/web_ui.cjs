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
    await enter(500, 347, 'receiver');
    await enter(500, 404, password);
    const socket = page.waitForEvent('websocket', ws => ws.url().endsWith('/hubs/chat'));
    await page.mouse.click(570, 459);
    await socket;
    await page.waitForTimeout(950);
    const read = response(api + 'rooms/' + room + '/read', 'POST');
    await page.mouse.click(130, 184);
    assert.equal((await read).status(), 204);
    await page.waitForTimeout(600);

    const peer = await browser.newContext();
    const send = (url, data) => peer.request.post(url, { data, headers: { 'X-DuChat': '1' } });
    assert.ok((await send(api + 'login', { name: 'sender', password })).ok());
    const refresh = response(messages, 'GET', 6500);
    assert.ok((await send(messages, { text: '实时推送', clientId: require('node:crypto').randomUUID() })).ok());
    assert.equal((await (await refresh).json()).at(-1).text, '实时推送');
    await page.waitForTimeout(750);
    const sent = [];
    await page.route(messages, async route => {
      if (route.request().method() !== 'POST') return route.continue();
      sent.push(route.request().postDataJSON().clientId);
      if (sent.length > 1) return route.continue();
      assert.ok((await route.fetch()).ok());
      await route.abort('failed');
    });
    await enter(635, 714, '只发一次');
    const retry = response(messages, 'POST', 28000);
    await page.mouse.click(1102, 714);
    assert.ok((await retry).ok());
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
