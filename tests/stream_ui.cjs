const {chromium} = require('playwright');
const assert = require('node:assert/strict');
const {TEST_URL: url, TEST_ROOM: room, TEST_PASSWORD: password, SIZE} = process.env;

async function run(browser) {
  assert.equal(new URL(url).hostname, '127.0.0.1');
  const page = await browser.newPage({viewport:{width:1152,height:794}, locale:'zh-CN'});
  const api = url + '/api/chat/';
  const login = await page.request.post(api + 'login', {headers:{'X-DuChat':'1'},data:{name:'player', password}});
  assert.ok(login.ok());
  const ranges = [];
  let complete = false;
  page.on('response', r => {
    if (r.url().includes('/live/stream/') && r.status() === 206) ranges.push(r.request().headers().range);
  });
  page.on('requestfinished', r => { if (r.url().includes('/live/stream/') && r.headers().range === 'bytes=0-') complete = true; });
  const ready = page.waitForResponse(r => r.url().endsWith('/thumbnail') && r.ok());
  await page.goto(url + '/chat?room=' + room);
  await ready;
  await page.waitForTimeout(800);
  const cdp = await page.context().newCDPSession(page);
  await cdp.send('Network.enable');
  await cdp.send('Network.emulateNetworkConditions', {offline:false, latency:15, downloadThroughput:1024*1024, uploadThroughput:1024*1024});
  const video = page.frameLocator('iframe[data-duchat-viewer]').locator('video');
  try {
    await page.mouse.click(1060, 647);
    await video.waitFor({timeout:7000});
    await video.evaluate(v => { v.muted = true; return v.play(); });
    assert.ok(!complete, 'should begin while the full response is still pending');
    await video.evaluate(v => new Promise((resolve,reject) => {
      const timer = setTimeout(() => reject(new Error('seek timeout')), 10000);
      v.onseeked = () => { clearTimeout(timer); resolve(); };
      v.currentTime = 21;
    }));
    assert.ok(await video.evaluate(v => v.currentTime >= 20));
    assert.ok(ranges.some(r => Number(r.match(/bytes=(\d+)-/)[1]) > 5242880), ranges.join(', '));
    console.log('PASS',SIZE,'bytes, playback at 1 MiB/s, seek to 21s, ranges', ranges);
  } catch(error) {
    await page.screenshot({path:'data/stream-failure.png'});
    throw error;
  }
}
(async () => {
  const browser = await chromium.launch({channel:'chrome',headless:true});
  try { await run(browser); } finally { await browser.close(); }
})().catch(error => {console.error(error);process.exitCode = 1;});
