// Exercise the actual Uno canvas and check effects via the HTTP boundary.
const { chromium } = require('playwright');
const assert = require('node:assert/strict');
const { TEST_URL: url, TEST_PASSWORD: password, TEST_ROOM: room } = process.env;
const api = url + '/api/chat/';
const path = api + 'rooms/' + room + '/messages';

async function run(browser) {
  assert.equal(new URL(url).hostname, '127.0.0.1');
  const page = await browser.newPage({
    viewport: { width: 1152, height: 794 }, locale: 'zh-CN' // Playwright's SW blocker reads navigator.serviceWorker in sandboxed srcdoc frames.
  });
  const errors = [];
  page.on('pageerror', error => errors.push(error.message));
  const wait = predicate => page.waitForResponse(predicate, { timeout: 12000 });
  const click = async (x, y) => { await page.mouse.click(x, y); await page.waitForTimeout(450); };
  const shot = async name => {
    if (process.env.DUCHAT_UI_CAPTURE === '1') await page.screenshot({path: 'data/dialogs/' + name + '.png'});
  };
  const reads = [];
  page.on('request', r => {
    if (r.url() === api + 'rooms/' + room + '/read') reads.push(r.postDataJSON().sequence);
  });
  try {
    assert.ok((await page.request.post(api + 'login', {
      data: { name: 'preview', password }, headers: { 'X-DuChat': '1' }
    })).ok());
    const ready = wait(r => r.url() === api + 'friends');
    await page.goto(url + '/chat');
    await ready;
    await page.waitForTimeout(950);
    const unread = wait(r => r.url() === path + '?after=4');
    await click(122, 84);
    assert.equal((await (await unread).json())[0].sequence, 5);
    await page.waitForTimeout(800);
    await shot('unread');
    assert.deepEqual(reads, []);
    await click(127, 24);
    const photos = wait(r => r.url().startsWith(api + 'search?') && r.url().includes('kind=media'));
    await click(124, 72);
    const hits = await (await photos).json();
    assert.equal(hits.length, 2);
    await page.waitForTimeout(700);
    await shot('media-grid');
    const image = seq => wait(r => r.url() === path + '/' + seq + '/attachment');
    const first = image(hits[0].sequence);
    await click(44, 136);
    assert.equal((await first).status(), 200);
    const second = image(hits[1].sequence);
    await page.keyboard.press('ArrowRight');
    assert.equal((await second).status(), 200);
    await page.keyboard.press('Escape');
    await page.waitForTimeout(350);
    await click(229, 26);
    await page.setViewportSize({width: 375, height: 760});
    await page.waitForTimeout(550);
    await click(270, 28);
    const scoped = wait(r => r.url().includes('room=' + room) && r.url().includes('kind=media'));
    await click(75, 71);
    assert.equal((await (await scoped).json()).length, 2);
    await shot('mobile-grid');
    assert.deepEqual(reads, []);
    await click(22, 26);
    await page.setViewportSize({width: 1152, height: 794});
    await page.waitForTimeout(550);
    await click(26, 26);
    const savedPath = api + 'rooms/' + process.env.TEST_SAVED + '/messages';
    const saved = wait(r => r.url().startsWith(savedPath.replace('/messages', '/changes')));
    await click(109, 377);
    await saved;
    let uploads = 0;
    page.on('request', r => { if (r.url().startsWith(api + 'uploads/') && r.method() === 'PUT') uploads++; });
    await page.evaluate(() => {
      const x = 704, y = 339;
      const data = new DataTransfer();
      data.items.add(new File([new Uint8Array(11 * 524288 + 12)], 'note.txt', {type:'text/plain'}));
      const target = document.elementFromPoint(x, y);
      for (const type of ['dragenter', 'dragover', 'drop']) {
        target.dispatchEvent(new DragEvent(type, { clientX:x, clientY:y, bubbles:true, cancelable:true, dataTransfer:data }));
      }
    });
    await page.waitForTimeout(700);
    await shot('staged-file');
    assert.equal(uploads, 0);
    const posted = wait(r => r.url() === savedPath && r.request().method() === 'POST');
    await click(1127, 770);
    const stored = await (await posted).json();
    assert.equal(uploads, 12);
    assert.equal(stored.attachment.name, 'note.txt');
    assert.equal(stored.attachment.size, 11 * 524288 + 12);
    assert.deepEqual(errors, []);
  } catch (error) {
    await page.screenshot({path: 'data/dialog-tools-failure.png'});
    throw error;
  }
}
(async () => {
  const browser = await chromium.launch({channel: 'chrome', headless: true});
  try { await run(browser); } finally { await browser.close(); }
})().catch(error => { console.error(error); process.exitCode = 1; });
