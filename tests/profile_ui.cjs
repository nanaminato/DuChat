// The Skia UI uses a fixed logical viewport. Assert the resulting server operations.
const assert = require('node:assert/strict');
const { chromium } = require('playwright');
const { TEST_URL: url, TEST_PASSWORD: password } = process.env;

async function run(browser) {
  assert.equal(new URL(url).hostname, '127.0.0.1');
  const page = await browser.newPage({
    viewport: { width: 1152, height: 794 }, locale: 'zh-CN' // Keep Playwright's service-worker shim out of sandboxed viewer frames.
  });
  const errors = [];
  page.on('pageerror', error => errors.push(error.message));
  const api = url + '/api/chat/';
  const wait = ms => page.waitForTimeout(ms);
  // The HTTP response can precede a full Skia layout of the unread timeline.
  // Allow the browser to present the new view before targeting its controls.
  async function settle() {
    await wait(450);
    await page.evaluate(async () => {
      for (let i = 0; i < 8; i++) await new Promise(resolve => requestAnimationFrame(resolve));
    });
  }
  async function click(x, y) {
    await page.mouse.click(x, y);
    await settle();
  }
  try {
    assert.ok((await page.request.post(api + 'login', {
      data: { name: 'preview', password }, headers: { 'X-DuChat': '1' }
    })).ok());
    const room = api + 'rooms/' + process.env.TEST_ROOM;
    const response = path => page.waitForResponse(r => r.url() === path, { timeout: 12000 });
    const ready = response(api + 'friends');
    await page.goto(url + '/chat');
    await ready;
    await wait(1050);
    const history = page.waitForResponse(r => r.url().startsWith(room + '/messages'));
    await click(115, 85);
    await history;
    await settle();
    const details = response(room + '/info');
    await click(1087, 26);
    const info = await (await details).json();
    assert.equal(info.bio, 'Hiking');
    assert.equal(info.commonGroups.length, 1);
    assert.deepEqual([info.media, info.voice, info.links], [2, 1, 1]);
    await settle();
    const avatar = response(api + 'avatars/hana');
    await click(904, 102);
    assert.ok((await avatar).ok());
    await page.frameLocator('iframe[data-duchat-viewer]').locator('#content img').waitFor({state:'visible'});
    await page.keyboard.press('Escape');
    await page.waitForSelector('iframe[data-duchat-viewer]', {state:'detached'});
    const muted = response(room + '/preference');
    await click(1113, 315);
    assert.deepEqual((await muted).request().postDataJSON(), { key: 'muted', value: true });
    await wait(400);
    const media = page.waitForResponse(r => r.url().includes('kind=media'), { timeout: 9000 });
    await click(967, 456);
    assert.equal((await (await media).json()).length, 2);
    const links = page.waitForResponse(r => r.url().includes('kind=links'), { timeout: 9000 });
    await click(998, 75);
    assert.equal((await (await links).json()).length, 1);
    const returned = response(room + '/info');
    await click(872, 27);
    await returned;
    await settle();
    await click(1125, 27);
    await settle();

    await page.setViewportSize({ width: 375, height: 740 });
    await settle();
    await settle();
    const narrow = response(room + '/info');
    await click(118, 27);
    await narrow;
    await settle();
    const unmuted = response(room + '/preference');
    await click(337, 322);
    assert.deepEqual((await unmuted).request().postDataJSON(), { key: 'muted', value: false });
    await click(105, 628); // common groups
    const group = page.waitForResponse(r => r.url().includes('/messages') && !r.url().startsWith(room), { timeout: 9000 });
    await click(105, 87);
    assert.ok((await group).ok());
    assert.deepEqual(errors, []);
  } catch (error) {
    await page.screenshot({path: 'data/profile-failure.png'});
    throw error;
  }
}
(async () => {
  const browser = await chromium.launch({channel: 'chrome', headless: true});
  try { await run(browser); } finally { await browser.close(); }
})().catch(error => { console.error(error); process.exitCode = 1; });
