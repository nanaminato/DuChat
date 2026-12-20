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
    const posts = [];
    page.on('request', r => {
      if (r.url() === api + 'rooms' && r.method() === 'POST') posts.push(r.postDataJSON());
    });
    const response = (path, method = 'GET') => page.waitForResponse(r =>
      r.url() === api + path && r.request().method() === method, { timeout: 18000 });
    const ready = response('friends');
    await page.goto(url + '/chat');
    await ready;
    await wait(1100);

    await click(108, 25);
    const lookup = response('people?q=receiver');
    await page.keyboard.insertText('@receiver');
    assert.equal((await (await lookup).json())[0].username, 'receiver');
    await wait(500);
    assert.deepEqual(posts, [], 'searching alone must not create a room');
    const opening = response('rooms', 'POST');
    await click(100, 155);
    const direct = (await (await opening).json()).id;
    assert.deepEqual(posts[0].members, ['receiver']);
    await wait(600);
    await click(600, 770);
    await page.keyboard.insertText('来自全局搜索');
    await wait(350);
    const sent = response('rooms/' + direct + '/messages', 'POST');
    await click(1128, 770);
    assert.ok((await sent).ok());

    await page.setViewportSize({ width: 375, height: 740 });
    await wait(700);
    await click(22, 27);
    const contacts = response('friends');
    await click(332, 695);
    await contacts;
    await click(80, 74);
    await page.keyboard.insertText('send');
    await wait(500);
    const second = response('rooms', 'POST');
    await click(80, 174);
    assert.ok((await second).ok());
    assert.deepEqual(posts[1].members, ['sender']);
    await wait(450);
    await click(22, 27);
    await click(332, 695);
    await click(110, 135);
    await click(154, 109);
    await page.keyboard.insertText('郊游');
    await click(324, 703);
    await click(74, 173); // select a contact
    await click(25, 27);  // back to the name
    await click(324, 703);
    await click(65, 106); // remove the preserved chip
    await click(85, 111);
    await page.keyboard.insertText('@Sender, sender, @visitor');
    await click(343, 111);
    assert.equal(posts.length, 2, 'the wizard must not create a group early');
    const group = response('rooms', 'POST');
    await click(337, 706);
    assert.ok((await group).ok());
    assert.deepEqual(posts[2], { type: 'group', members: ['sender'], title: '郊游' });
    assert.deepEqual(errors, []);
  } catch (error) {
    await page.screenshot({path: 'data/contacts-failure.png'});
    throw error;
  }
}
(async () => {
  const browser = await chromium.launch({channel: 'chrome', headless: true});
  try { await run(browser); } finally { await browser.close(); }
})().catch(error => { console.error(error); process.exitCode = 1; });
