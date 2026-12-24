const {chromium} = require('playwright');
const assert = require('node:assert/strict');
const {TEST_URL:url, TEST_PASSWORD:password, TEST_ROOM:room}=process.env;
const api = url + '/api/chat/';
async function run(browser) {
    assert.equal(new URL(url).hostname,'127.0.0.1');
    const page=await browser.newPage({viewport:{width:1152,height:794},locale:'zh-CN',hasTouch:true});
    const errors=[];
    page.on('pageerror',e=>errors.push(e.message));
    const post=async(path,data)=>{
        const r=await page.request.post(api+path,{headers:{'X-DuChat':'1'},data});
        assert.ok(r.ok(),path+' '+r.status());
        return r;
    };
    const shot=async name=>{
        if(process.env.DUCHAT_UI_CAPTURE==='1')await page.screenshot({path:'data/media-qa/'+name+'.png'});
    };
    try{
        await post('login',{name:'alex',password});
        await page.goto(url+'/duchat.js');
        // Synthetic landscape and a silent canvas video. No camera or microphone access.
        const fixtures=await page.evaluate(async()=>{
            const c=document.createElement('canvas');
            c.width=1080;c.height=720;
            const g=c.getContext('2d');
            const draw=x=>{
                const sunset=g.createLinearGradient(0,0,0,720);
                ['#414679','#bb7a99','#ffdba6','#efa482','#443c68'].forEach((color,i)=>sunset.addColorStop(i/4,color));
                g.fillStyle=sunset;g.fillRect(0,0,1080,720);
                g.fillStyle='#fff6cf';g.beginPath();g.arc(x,320,94,0,Math.PI*2);g.fill();
                for(let n=0;n<4;n++){
                    g.fillStyle=['#af6880','#7b5978','#433d61','#1b223a'][n];g.beginPath();g.moveTo(0,720);
                    for(let i=0;i<=1080;i++){
                        const y=355+85*n+Math.sin(i/180+n)*86+Math.sin(i/47+n)*18+Math.cos(i/16+n)*4;
                        g.lineTo(i,y);
                    }
                    g.lineTo(1080,720);g.fill();
                }
            };
            draw(680);
            const png=c.toDataURL().split(',')[1];
            const stream=c.captureStream(12);
            const recorder=new MediaRecorder(stream,{mimeType:'video/webm;codecs=vp8'});
            const chunks=[];recorder.ondataavailable=e=>chunks.push(e.data);
            const done=new Promise(resolve=>recorder.onstop=resolve);
            recorder.start();
            for(let i=0;i<32;i++){draw(560+i*5);await new Promise(r=>setTimeout(r,90))}
            recorder.stop();await done;stream.getTracks().forEach(t=>t.stop());
            const reader=new FileReader();
            const result=new Promise(resolve=>reader.onload=()=>resolve(reader.result.split(',')[1]));
            reader.readAsDataURL(new Blob(chunks));
            return [png,await result];
        });
        // Two-frame, two-color GIF.
        const gif=Buffer.from('47494638396101000100800000ffe39a5683da21ff0b4e45545343415045322e30030100000021f904000a0000002c000000000100010000020244010021f904000a0000002c00000000010001000002024c01003b','hex');
        for(const [name,mimeType,buffer] of [['sunset.png','image/png',Buffer.from(fixtures[0],'base64')],
            ['colors.gif','image/gif',gif],['sunset.webm','video/webm',Buffer.from(fixtures[1],'base64')]]) {
            if(process.env.DUCHAT_UI_CAPTURE==='1')require('node:fs').writeFileSync('data/media-qa/'+name,buffer);
            const r=await page.request.post(api+'attachments',{headers:{'X-DuChat':'1'},multipart:{file:{name,mimeType,buffer}}});
            const file=await r.json();assert.equal(file.mime,mimeType);
            await post('rooms/'+room+'/messages',{clientId:require('node:crypto').randomUUID(),text:name==='sunset.png'?'落日余晖':'',attachmentId:file.id});
        }
        await post('login',{name:'viewer',password});
        await post('rooms/'+room+'/read',{sequence:3});
        const thumbnails = new Set();
        const ranges = [];
        const originals = [];
        page.on('response', r => {
            if (r.url().endsWith('/thumbnail') && r.ok()) thumbnails.add(r.url());
            if (r.url().includes('/live/stream/') && r.status() === 206) ranges.push(r.request().headers().range);
            if (r.url().endsWith('/attachment')) originals.push(r.url());
        });
        const ready=page.waitForResponse(r=>r.url().includes('/changes')&&r.ok());
        await page.goto(url+'/chat?room='+room);
        await ready;await page.waitForTimeout(900);
        await shot('before-viewer');
        await page.mouse.click(370,675);
        const frame=page.frameLocator('iframe[data-duchat-viewer]');
        const wait=async selector=>frame.locator(selector).waitFor({state:'visible',timeout:8500});
        await wait('#transport');
        assert.equal(originals.length,0,'viewer must not prefetch the original video');
        assert.ok(ranges.some(value => value?.startsWith('bytes=')));
        assert.ok(thumbnails.size>=2,'expected image and video previews');
        assert.ok(await frame.locator('video').evaluate(v=>v.src.includes('/live/stream/')));
        assert.equal(await frame.locator('#count').textContent(),'3 / 3');
        await shot('video');
        await frame.locator('video').evaluate(v=>v.play());
        await page.keyboard.press('Space');
        assert.equal(await frame.locator('video').evaluate(v=>v.paused),true);
        await frame.locator('#speed').click();
        assert.equal(await frame.locator('video').evaluate(v=>v.playbackRate),1.25);
        await page.keyboard.press('ArrowLeft');await wait('#motion');
        await frame.locator('#motion').click();await wait('#content canvas');
        await frame.locator('#motion').click();await wait('#content img');
        await page.keyboard.press('ArrowLeft');await wait('#caption');
        await wait('#tools');await page.mouse.move(510,340);await shot('photo');
        await page.mouse.wheel(0,-140);
        await page.waitForTimeout(200);
        assert.notEqual(await frame.locator('#reset').textContent(),'100%');
        await frame.locator('#reset').click();
        await page.setViewportSize({width:375,height:760});await page.waitForTimeout(450);
        await shot('mobile');
        assert.ok(await frame.locator('body').evaluate(b=>b.scrollWidth<=innerWidth));
        await page.touchscreen.tap(180,330);await page.touchscreen.tap(180,330);
        assert.notEqual(await frame.locator('#reset').textContent(),'100%');
        await page.keyboard.press('0');
        const session=await page.context().newCDPSession(page);
        const touch=(type,x)=>session.send('Input.dispatchTouchEvent',{type,touchPoints:x?[{x,y:350}]:[]});
        await touch('touchStart',292);await touch('touchMove',178);await touch('touchMove',58);await touch('touchEnd');
        await wait('#motion');
        await page.keyboard.press('ArrowRight');await wait('#transport');
        await shot('mobile-video');
        await page.keyboard.press('Escape');
        await page.waitForSelector('iframe[data-duchat-viewer]',{state:'detached',timeout:4500});
        assert.equal(page.context().pages().length,1);
        assert.deepEqual(errors,[]);
        console.log('PASS unified inline video/GIF/photo, keyboard, speed, zoom, mobile touch and dismissal');
    }catch(e){
        console.log('page errors',errors);
        await page.screenshot({path:'data/viewer-failure.png'});
        throw e;
    }
}
(async()=>{
    const browser=await chromium.launch({channel:'chrome',headless:true});
    try{await run(browser)}finally{await browser.close()}
})().catch(e=>{console.error(e);process.exitCode=1});
