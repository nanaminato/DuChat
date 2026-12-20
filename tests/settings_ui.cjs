// Pixel regression for the full-window scrim. Uno draws the app into a Skia canvas.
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
  const sample = () => page.screenshot({ clip: { x: 820, y: 310, width: 96, height: 80 } });
  async function steadyMask() {
    await page.mouse.move(570, 58);
    await wait(350);
    const inside = await sample();
    await page.mouse.move(970, 490);
    await wait(350);
    assert.ok(inside.equals(await sample()), 'pointer exit changed the dimming color');
    await page.mouse.down();
    await wait(300);
    assert.ok(inside.equals(await sample()), 'pressing outside changed the dimming color');
    await page.mouse.up();
    await wait(500);
    assert.ok(!inside.equals(await sample()), 'outside click did not dismiss the overlay');
  }
  async function prefs() {
    return page.evaluate(async () => JSON.parse(await (await import('/duchat.js')).read('preferences') || '{}'));
  }
  try {
    assert.ok((await page.request.post(api + 'login', {
      data: { name: 'preview', password }, headers: { 'X-DuChat': '1' }
    })).ok());
    const loaded = page.waitForResponse(r => r.url() === api + 'friends');
    await page.goto(url + '/chat');
    await loaded;
    await wait(1000);
    const original = await sample();
    await click(26, 26);
    await steadyMask(); // Drawer
    await click(26, 26);
    await click(95, 415);
    await steadyMask(); // Light
    assert.ok(original.equals(await sample()));
    await click(26, 26);
    await click(95, 415);
    await click(480, 252);
    const updated = page.waitForResponse(r => r.url() === api + 'settings/notifications'
      && r.request().method() === 'POST', { timeout: 6000 });
    await click(732, 323);
    assert.ok((await updated).ok());
    assert.equal((await (await page.request.get(api + 'settings')).json()).notifications.direct, false);
    await click(404, 54);
    await click(488, 416);
    await click(732, 385);
    assert.equal((await prefs())['manualPhoto.direct'], true);
    await click(404, 54);
    await click(487, 493);
    await click(730, 101);
    assert.equal((await prefs()).powerSave, true);
    await click(730, 101);
    assert.equal((await prefs()).powerSave, false);
    await click(404, 54);
    await click(488, 334);
    await click(605, 176);
    assert.equal((await prefs()).mode, 'dark');
    await steadyMask();
    await page.setViewportSize({ width: 375, height: 740 });
    await wait(450);
    await click(25, 28);
    await click(108, 470);
    await click(115, 238);
    await click(334, 123);
    assert.equal((await prefs()).hideAlerts, true);
    assert.deepEqual(errors, []);
  } catch (error) {
    await page.screenshot({path:'data/settings-failure.png'});
    throw error;
  }
}

(async () => {
  const browser = await chromium.launch({channel:'chrome', headless:true});
  try { await run(browser); } finally { await browser.close(); }
})().catch(error => { console.error(error); process.exitCode = 1; });
