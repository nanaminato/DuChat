// Run after demo.py starts. Requires Playwright and Google Chrome.
const { chromium } = require('playwright');
const path = require('node:path');
const output = path.resolve(__dirname,'../../data/uno-proof');
(async () => {
  const browser = await chromium.launch({channel:'chrome',headless:true});
  const page = await browser.newPage({viewport:{width:1174,height:821},locale:'zh-CN'});
  const errors = [];
  const compressed = new Set();
  page.on('response', r => { if (r.headers()['content-encoding'] === 'br') compressed.add(r.url()); });
  page.on('requestfailed',r=>console.log('request failed',r.url().slice(0,128),r.failure()));
  page.on('pageerror', e => errors.push(e.message));
  page.on('response', r => {if(r.status()>=400) errors.push([r.status(),r.url()])});
  page.on('console', e=>{if(e.type()==='error') console.error(e.text().slice(0,350))});
  const history = r=>r.url().includes('/messages') && r.request().method()==='GET' && r.ok();
  const snapshot = name=>page.screenshot({path:path.join(output,name+'.png')});
  try {
    const start = Date.now();
    const loaded = page.waitForResponse(history,{timeout:45000});
    await page.goto('http://127.0.0.1:5297/', {waitUntil:'domcontentloaded'});
    await loaded;
    console.log('First history response (ms)',Date.now()-start);
    await page.waitForResponse(history);
    await snapshot('web-initial');
    await page.waitForResponse(history);
    await snapshot('web');
    console.log('Brotli resources',compressed.size);
    console.log('Resource bytes',await page.evaluate(()=>performance.getEntriesByType('resource').reduce((n,x)=>n+x.transferSize,0)));
    if (process.argv.includes('--snapshot')) {
      const response = await loaded;
      console.log('latest', (await response.json()).slice(-2).map(m=>[m.sequence,m.text]));
      await page.setViewportSize({width:390,height:844});
      await page.waitForResponse(history);
      await snapshot('web-phone');
      return;
    }
    // The Uno Skia surface is a canvas. Use the fixed viewport above and verify each action via the actual server response.
    const press = async (x,y,waitFor) => {
      const response=page.waitForResponse(waitFor,{timeout:6000});
      await page.mouse.click(x,y);
      return (await response).json();
    };
    const first = await press(106,635,r=>history(r)&&!r.url().includes('?'));
    if(first.length!==50 || !first.every((m,i)=>m.sequence===9951+i)) throw Error('Wrong last page');
    await page.waitForResponse(history);
    await page.mouse.move(649,340);
    for(let i=0; i<24; i++) await page.mouse.wheel(0,-780);
    await page.waitForResponse(history);
    await snapshot('archive');
    const previous=await press(751,114,r=>history(r)&&r.url().includes('before=9951'));
    if(previous.length!==50 || !previous.every((m,i)=>m.sequence===9901+i)) throw Error('Wrong previous page');
    await page.waitForResponse(history);
    await snapshot('archive-more');
    console.log('PASS 10000 records, requested 9951..10000 and 9901..9950');
    await press(94,201,r=>history(r)&&!r.url().includes('?'));
    await page.waitForResponse(history);
    await page.mouse.click(538,774);
    await page.keyboard.insertText('网页端也收到了，周六见！');
    await snapshot('composing');
    const sent=await press(1120,774,r=>r.url().endsWith('/messages')&&r.request().method()==='POST');
    if (sent.text !== '网页端也收到了，周六见！') throw Error('Chinese text did not round-trip');
    console.log('Web sent',sent.sequence,sent.text);
    await page.waitForResponse(history);
    await page.waitForResponse(history);
    await snapshot('sent');
    await page.setViewportSize({width:390,height:844});
    await page.waitForResponse(history);
    await snapshot('narrow');
    console.log('Errors',JSON.stringify(errors).slice(0,400));
  } catch (e) {
    await snapshot('web-error');
    console.error(errors.slice(0,5));
    throw e;
  } finally {await browser.close();}
})().catch(e=>{console.error(e);process.exitCode=1});
