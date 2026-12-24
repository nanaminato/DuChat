// Uno's Skia canvas uses logical coordinates. Verify the effect via real HTTP responses.
const { chromium } = require('playwright');
const assert = require('node:assert/strict');
const { TEST_URL: origin, TEST_PASSWORD: password, TEST_ROOM: room, TEST_SAVED: saved } = process.env;

async function run(browser) {
  assert.equal(new URL(origin).hostname, '127.0.0.1');
  const page = await browser.newPage({
    viewport: { width: 1152, height: 794 }, locale: 'zh-CN', serviceWorkers: 'block'
  });
  const errors = [];
  page.on('pageerror', error => errors.push(error.message));
  const api = origin + '/api/chat/';
  const response = (path, method = 'GET') => page.waitForResponse(
    r => r.url() === api + path && r.request().method() === method, { timeout: 15000 });
  async function click(x, y, button = 'left') {
    await page.mouse.click(x, y, { button });
    await page.waitForTimeout(450);
  }
  try {
    assert.ok((await page.request.post(api + 'login', {
      data: { name: 'preview', password }, headers: { 'X-DuChat': '1' }
    })).ok());
    const ready = response('friends');
    await page.goto(origin + '/chat');
    await ready;
    await page.waitForTimeout(1000);
    const history = response('rooms/' + room + '/changes');
    await click(126, 88);
    await history;
    await click(350, 722, 'right');
    const reaction = response('rooms/' + room + '/messages/3/reaction', 'PUT');
    await click(383, 510);
    assert.equal((await reaction).status(), 204);
    await page.waitForTimeout(650);
    await click(348, 698, 'right');
    await click(434, 760);  // Start with the third message.
    await click(362, 605);  // Add the first message.
    await click(1124, 25);
    const forwards = [];
    page.on('response', r => {
      if (r.url() === api + 'rooms/' + saved + '/forward' && r.ok()) forwards.push(r.request().postDataJSON().sequence);
    });
    await click(480, 374);
    for (let i = 0; i < 30 && forwards.length < 2; i++) await page.waitForTimeout(100);
    assert.deepEqual(forwards, [1, 3]);
    await page.mouse.move(256, 255);
    await page.mouse.down();
    await page.mouse.move(330, 255, { steps: 14 });
    await page.mouse.up();
    await page.waitForTimeout(450);
    const width = await page.evaluate(async () => {
      const { read } = await import('/duchat.js');
      return JSON.parse(await read('preferences')).railWidth;
    });
    assert.ok(width > 310 && width < 350);
    // Never access hardware. A zero-valued source still exercises MediaRecorder and WAV conversion.
    await page.evaluate(() => {
      Object.defineProperty(navigator.mediaDevices, 'getUserMedia', { value: async () => {
        const audio = window.testAudio ??= new AudioContext();
        const output = audio.createMediaStreamDestination();
        const zero = audio.createConstantSource();
        zero.offset.value = 0;
        zero.connect(output);
        zero.start();
        window.testTrack = output.stream.getAudioTracks()[0];
        return output.stream;
      } });
    });
    let uploads = 0;
    page.on('request', r => { if (r.url().startsWith(api + 'uploads/') && r.method() === 'PUT') uploads++; });
    const reopen = page.waitForResponse(r => r.url().startsWith(api + 'rooms/' + room + '/changes?after='));
    await click(126, 88);
    await reopen;
    const startVoice = async () => {
      await click(1128, 766);
      await click(564, 412);
      await page.waitForFunction(() => window.testTrack?.readyState === 'live', null, { timeout: 4500 });
    };
    await startVoice();
    await page.keyboard.press('Escape');
    await page.waitForFunction(() => window.testTrack.readyState === 'ended');
    await page.waitForTimeout(450);
    await startVoice();
    await page.waitForTimeout(1000);
    await click(560, 395);
    await page.waitForFunction(() => window.testTrack.readyState === 'ended');
    await page.waitForTimeout(650);
    assert.equal(uploads, 0, 'cancel and preview must stay local');
    const posted = response('rooms/' + room + '/messages', 'POST');
    await click(575, 412);
    const delivery = await posted;
    assert.ok(delivery.ok());
    assert.equal(uploads, 1);
    const voice = await delivery.json();
    assert.equal(voice.attachment.mime, 'audio/wav');
    assert.ok(voice.attachment.size > 44);
    // Use the real browser network stack. File download handlers can return a
    // successful-looking 204 to fetch even when a separate HTTP client gets 200.
    const path = 'rooms/' + room + '/messages/' + voice.sequence + '/attachment';
    const streamed = await page.evaluate(async url => {
      const read = async query => {
        const r = await fetch(url + query, { headers: { 'X-DuChat': '1' } });
        const bytes = await r.arrayBuffer();
        return { status: r.status, size: bytes.byteLength, disposition: r.headers.get('content-disposition'),
          hash: Array.from(new Uint8Array(await crypto.subtle.digest('SHA-256', bytes))) };
      };
      return [await read(''), await read('?download=false')];
    }, api + path);
    for (const r of streamed) {
      assert.equal(r.status, 200);
      assert.equal(r.size, voice.attachment.size);
      assert.equal(r.disposition, null);
    }
    assert.deepEqual(streamed[0].hash, streamed[1].hash);
    await page.evaluate(() => window.testAudio.close());
    assert.deepEqual(errors, []);
  } catch (error) {
    await page.screenshot({ path: 'data/message-actions-failure.png' });
    throw error;
  }
}

(async () => {
  const browser = await chromium.launch({ channel: 'chrome', headless: true });
  try { await run(browser); } finally { await browser.close(); }
})().catch(error => { console.error(error); process.exitCode = 1; });
