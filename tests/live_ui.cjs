// No physical microphone/camera and no public signaling or relay service.
const { chromium } = require('playwright');
const assert = require('node:assert/strict');
const { TEST_URL: url, TEST_PASSWORD: password, TEST_ROOM: room } = process.env;
assert.equal(new URL(url).hostname, '127.0.0.1');
const api = url + '/api/chat/';
async function run(browser) {
  const a = await browser.newPage({locale:'en', viewport:{width:1152,height:794}});
  const b = await browser.newPage({locale:'en', viewport:{width:375,height:740}});
  const post = (page, path, data) => page.request.post(api + path, {data,headers:{'X-DuChat':'1'}});
  for(const [page,name] of [[a,'first'],[b,'second']]){
    assert.ok((await post(page,'login',{name,password})).ok());
    const loaded=page.waitForResponse(r=>r.url()===api+'friends');
    await page.goto(url+'/chat');
    await loaded;
  }
  async function online(expected) {
    for (let i=0;i<60;i++){
      const rooms=await (await a.request.get(api+'rooms')).json();
      if(rooms[0].online===expected)return;
      await a.waitForTimeout(250);
    }
    throw Error('Unexpected contact status');
  }
  await online(true);
  const invite=await post(a,'rooms/'+room+'/call',{video:true});
  assert.ok(invite.ok());
  const offer=await invite.json();
  const accepted=await post(b,'calls/'+offer.id+'/reply',{accept:true});
  assert.ok(accepted.ok());
  const answer=await accepted.json();
  const sessions=[];
  for(const [page,grant] of [[a,offer],[b,answer]]){
    await page.evaluate(async key=>(await import('/duchat.js')).openLive('/live.html#call/'+key+'/en'),grant.token);
    const frame=page.frameLocator('iframe[title="DuChat"]');
    await frame.locator('#start').click({timeout:10000});
    sessions.push(frame);
  }
  for(const frame of sessions){
    await frame.locator('#status').filter({hasText:'Connected'}).waitFor({timeout:25000});
    const tracks=await frame.locator('#remote').evaluate(v=>v.srcObject.getTracks().map(t=>t.kind).sort());
    assert.deepEqual(tracks,['audio','video']);
    await frame.locator('#mic').click();
    assert.equal(await frame.locator('#mic').getAttribute('aria-pressed'),'false');
    await frame.locator('#options').click();
    await frame.locator('#devices select').first().waitFor({timeout:5000});
  }
  await sessions[0].locator('#end').click();
  await sessions[1].locator('#status').filter({hasText:'Call ended'}).waitFor({timeout:10000});
  assert.equal(await sessions[1].locator('#self').evaluate(v=>v.srcObject),null);
  // Generate a short silent WebM fixture locally, then exercise real decoding and replay protection.
  const video = await a.evaluate(async (room) => {
    const canvas = document.createElement('canvas');
    canvas.width = 96; canvas.height = 64;
    const ctx = canvas.getContext('2d');
    const stream=canvas.captureStream(10);
    const writer = new MediaRecorder(stream,{mimeType:'video/webm;codecs=vp8'});
    const chunks=[];
    writer.ondataavailable=e=>chunks.push(e.data);
    const done = new Promise(resolve=>writer.onstop=resolve);
    writer.start();
    for(let i=0;i<5;i++){
      ctx.fillStyle = i%2 ? '#123456' : '#234567';
      ctx.fillRect(0,0,96,64);
      await new Promise(resolve=>setTimeout(resolve,130));
    }
    writer.stop();await done;stream.getTracks().forEach(t=>t.stop());
    const form=new FormData();
    form.append('file',new Blob(chunks,{type:'video/webm'}),'clip.webm');
    const upload=await fetch('/api/chat/attachments',{method:'POST',headers:{'X-DuChat':'1'},body:form});
    return upload.json();
  },room);
  assert.equal(video.mime,'video/webm');
  const path='rooms/'+room+'/messages';
  const sent=await (await post(a,path,{text:'',clientId:require('node:crypto').randomUUID(),attachmentId:video.id})).json();
  const play=await (await post(a,path+'/'+sent.sequence+'/play',{})).json();
  await a.evaluate(async key=>(await import('/duchat.js')).openLive('/live.html#video/'+key+'/en'),play.token);
  const player=a.frameLocator('iframe[title="DuChat"]');
  await player.locator('#remote').evaluate(async v=>{
    if(!v.readyState)await new Promise((resolve,reject)=>{v.addEventListener('loadeddata',resolve,{once:true});setTimeout(()=>reject(Error('video timeout')),6000)});
    await v.play();
  });
  await player.locator('#remote').evaluate(v=>{if(v.videoWidth!==96)throw Error('Missing video track')});
  assert.equal((await post(a,'live/play',play)).status(),404);
  await player.locator('#exit').click();
  console.log('PASS silent WebM upload, browser decoding and single-use playback grant');
  await b.close();
  await online(false);
  console.log('PASS two isolated browser clients, synthetic voice/video, mute, device list, hangup and contact presence');
}
(async()=>{
  const browser=await chromium.launch({channel:'chrome',headless:true,
    args:['--use-fake-device-for-media-stream','--use-fake-ui-for-media-stream']});
  try {await run(browser)} finally {await browser.close()}
})().catch(e=>{console.error(e);process.exitCode=1});
