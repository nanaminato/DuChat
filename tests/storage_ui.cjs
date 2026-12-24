const { chromium } = require('playwright');
const assert = require('node:assert/strict');
const { createHash } = require('node:crypto');

async function run(browser) {
  const { TEST_URL: origin, TEST_PASSWORD: password } = process.env;
  assert.equal(new URL(origin).hostname, '127.0.0.1');
  const page = await browser.newPage({ viewport: { width: 1152, height: 794 }, locale: 'zh-CN' });
  const api = origin + '/api/chat/';
  const headers = { 'X-DuChat': '1' };
  const post = (path, data) => page.request.post(api + path, {data, headers});
  assert.ok((await post('login', { name: 'storage', password })).ok());
  const me = await (await page.request.get(api + 'me')).json();
  const account = createHash('sha256').update(origin + '//' + me.id).digest('hex').toUpperCase();
  await page.goto(origin + '/duchat.js');
  const oldKey = 'history' + account;
  await page.evaluate(async key => (await import('/duchat.js')).save(key, '{"legacy":[]}'), oldKey);
  const stored = () => page.evaluate(async key => (await import('/duchat.js')).read(key), oldKey);
  const enter = async () => {
    const ready = page.waitForResponse(r => r.url() === api + 'me');
    await page.goto(origin + '/chat');
    await ready;
    await page.waitForTimeout(1300);
  };
  await enter();
  if (process.env.DUCHAT_UI_CAPTURE === '1') await page.screenshot({path:'data/storage-confirm.png'});
  await page.mouse.click(490, 448);
  await page.waitForTimeout(700);
  assert.equal(await stored(), '{"legacy":[]}');
  await enter();
  const ready = page.waitForResponse(r => r.url() === api + 'friends', {timeout:6000});
  await page.mouse.click(792, 448);
  await ready;
  assert.equal(await stored(), '');
  console.log('PASS incompatible client cache cancel and confirm');
  const room = (await (await post('saved', {})).json()).id;
  const path = api + 'rooms/' + room;
  await enter();
  const openRoom = async () => {
    await page.mouse.click(26, 26);
    await page.waitForTimeout(550);
    const changes = page.waitForResponse(r => r.url().startsWith(path + '/changes'), {timeout:8000});
    await page.mouse.click(110, 377);
    await changes;
    await page.waitForTimeout(700);
  };
  await openRoom();
  const size = 11 * 524288 + 7;
  await page.evaluate(size => {
    const transfer = new DataTransfer();
    const data = new Uint8Array(size);
    data[0] = 77;
    data[size - 1] = 88;
    transfer.items.add(new File([data], 'restart.bin'));
    document.elementFromPoint(704, 339).dispatchEvent(new DragEvent('drop',
      {clientX:704, clientY:339, bubbles:true, cancelable:true, dataTransfer:transfer}));
  }, size);
  await page.waitForTimeout(450);
  const offsets = [];
  let interrupted;
  const lost = new Promise(resolve => { interrupted = resolve; });
  await page.route('**/uploads/*?offset=*', async route => {
    const offset = Number(new URL(route.request().url()).searchParams.get('offset'));
    offsets.push(offset);
    if (offset === 524288 && offsets.length === 2) {
      const sent = await route.fetch();
      assert.equal(sent.status(), 200);
      await route.abort();
      interrupted();
    } else await route.continue();
  });
  await page.mouse.click(1127, 770);
  await Promise.race([lost, page.waitForTimeout(12000).then(() => { throw new Error('No upload'); })]);
  const posted = page.waitForResponse(r => r.url() === path + '/messages' && r.request().method() === 'POST', {timeout:30000});
  await page.reload();
  const result = await (await posted).json();
  assert.equal(result.attachment.size, size);
  assert.deepEqual(offsets, Array.from({length:12}, (_, i) => i * 524288));
  const bytes = await (await page.request.get(path + '/messages/1/attachment?download=false')).body();
  assert.equal(bytes.length, size);
  assert.equal(bytes[0], 77);
  assert.equal(bytes.at(-1), 88);
  await openRoom();
  const entry = await page.evaluate(async key => {
    const { historyRange } = await import('/duchat.js');
    return JSON.parse(await historyRange(key, key + '~', 1, ''));
  }, 'h2/' + account + '/m/' + room + '/');
  assert.equal(entry[0].attachment.id, result.attachment.id);
  // Use a real writable file handle isolated in the browser's origin-private file system.
  await page.evaluate(() => {
    window.showSaveFilePicker = async () => (await navigator.storage.getDirectory()).getFileHandle('saved.bin', {create:true});
  });
  const ranges = [];
  page.on('request', r => {
    if (r.url().endsWith('/attachment?download=false')) ranges.push(r.headers().range);
  });
  const lastRange = page.waitForResponse(r => r.status() === 206 &&
    r.request().headers().range === 'bytes=5767168-5767174', {timeout:15000});
  await page.mouse.click(1035, 694);
  await lastRange;
  try {
    // A range response precedes the IndexedDB flush and final file handle close.
    let written = 0;
    for (let attempt = 0; attempt < 100; attempt++) {
      written = await page.evaluate(async () => {
        const dir = await navigator.storage.getDirectory();
        const file = await dir.getFileHandle('saved.bin').catch(() => null);
        return file ? (await file.getFile()).size : 0;
      });
      if (written === size) break;
      await page.waitForTimeout(100);
    }
    assert.equal(written, size);
  } catch (error) {
    await page.screenshot({path:'data/storage-download-failure.png'});
    console.log(ranges);
    throw error;
  }
  if (process.env.DUCHAT_UI_CAPTURE === '1') await page.screenshot({path:'data/storage-downloaded.png'});
  const digest = await page.evaluate(async () => {
    const handle = await (await navigator.storage.getDirectory()).getFileHandle('saved.bin');
    const data = await (await handle.getFile()).arrayBuffer();
    return Array.from(new Uint8Array(await crypto.subtle.digest('SHA-256', data)));
  });
  assert.deepEqual(digest, Array.from(createHash('sha256').update(bytes).digest()));
  assert.deepEqual(ranges, offsets.map(n => 'bytes=' + n + '-' + (Math.min(n + 524288, size) - 1)));
  console.log('PASS browser save with byte ranges and matching SHA-256');
  console.log('PASS browser IndexedDB outbox resume after lost acknowledgement, 12 chunks and cached message');
}

(async () => {
  const browser = await chromium.launch({ channel:'chrome', headless:true });
  try { await run(browser); } finally { await browser.close(); }
})().catch(error => { console.error(error); process.exitCode = 1; });
