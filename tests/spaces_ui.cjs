// The Skia UI uses a fixed logical viewport. Assert the resulting server operations.
const assert = require('node:assert/strict');
const { chromium } = require('playwright');
const { TEST_URL: url, TEST_PASSWORD: password } = process.env;

async function run(browser) {
  assert.equal(new URL(url).hostname, '127.0.0.1');
  const page = await browser.newPage({
    viewport: { width: 1152, height: 794 }, locale: 'zh-CN', serviceWorkers: 'block'
  });
  const errors = [];
  page.on('pageerror', error => errors.push(error.message));
  const api = url + '/api/chat/';
  const wait = ms => page.waitForTimeout(ms);
  async function click(x, y) {
    await page.mouse.click(x, y);
    await wait(450);
  }
  try {
    assert.ok((await page.request.post(api + 'login', {
      data: { name: 'visitor', password }, headers: { 'X-DuChat': '1' }
    })).ok());
    const writes = [];
    page.on('request', r => {
      if (r.method() === 'POST' && (r.url().endsWith('/channels') || r.url().endsWith('/subscription')))
        writes.push(r.postDataJSON());
    });
    const response = (suffix, method = 'GET') => page.waitForResponse(r =>
      r.url().endsWith(suffix) && r.request().method() === method, { timeout: 14000 });
    const ready = response('/friends');
    await page.goto(url + '/chat');
    await ready;
    await wait(1200);

    await click(26, 26);
    await click(95, 256);
    await click(552, 359);
    await page.keyboard.insertText('取消示例');
    await click(679, 498);
    assert.deepEqual(writes, []);
    await click(103, 25);
    const directory = page.waitForResponse(r => r.url().includes('/channels?') && r.request().method() === 'GET');
    await click(73, 70);
    await directory;
    await wait(550);
    await click(85, 158);
    assert.deepEqual(writes, [], 'opening a channel preview must not subscribe');
    const join = response('/subscription', 'POST');
    await click(572, 495);
    assert.ok((await join).ok());
    assert.deepEqual(writes, [{ subscribed: true }]);
    await wait(750);
    await click(26, 26);
    await click(95, 256);
    await click(552, 359);
    await page.keyboard.insertText('新频道');
    await click(489, 428);
    await page.keyboard.insertText('每周更新');
    const creation = response('/channels', 'POST');
    await click(732, 495);
    assert.ok((await creation).ok());
    assert.deepEqual(writes[1], { title: '新频道', description: '每周更新' });
    assert.deepEqual(errors, []);
  } catch (error) {
    await page.screenshot({path: 'data/spaces-failure.png'});
    throw error;
  }
}
(async () => {
  const browser = await chromium.launch({channel: 'chrome', headless: true});
  try { await run(browser); } finally { await browser.close(); }
})().catch(error => { console.error(error); process.exitCode = 1; });
