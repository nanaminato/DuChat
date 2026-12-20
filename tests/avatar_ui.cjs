const assert = require('node:assert/strict');
const {chromium} = require('playwright');
const {TEST_URL:url, TEST_PASSWORD:password} = process.env;

async function run(browser) {
    assert.equal(new URL(url).hostname,'127.0.0.1');
    const page=await browser.newPage({viewport:{width:1152,height:794},locale:'zh-CN',hasTouch:true});
    const api=url+'/api/chat/';
    const errors=[],writes=[];
    page.on('pageerror', e=>{errors.push(e.message);console.error(e.message)});
    page.on('request',r=>{
        if(r.method()!=='GET' && /\/(channels|avatar)$/.test(r.url()))writes.push(r.url());
    });
    await page.addInitScript(()=>{window.showOpenFilePicker=undefined});
    const wait=ms=>page.waitForTimeout(ms);
    async function click(x,y){await page.mouse.click(x,y);await wait(500)}
    const selector='iframe[data-duchat-viewer]';
    const frame=page.frameLocator(selector);
    const shot=async name=>{
        if(process.env.DUCHAT_UI_CAPTURE==='1')await page.screenshot({path:'data/avatar-qa/'+name+'.png'});
    };
    try {
        assert.ok((await page.request.post(api+'login',{data:{name:'avatarqa',password},headers:{'X-DuChat':'1'}})).ok());
        const ready=page.waitForResponse(r=>r.url()===api+'friends');
        await page.goto(url+'/chat');
        await ready;await wait(1200);
        const buffer=Buffer.from(await page.evaluate(()=>{
            const c=document.createElement('canvas');c.width=2048;c.height=1200;
            const ctx=c.getContext('2d');
            const bg=ctx.createLinearGradient(0,0,0,1200);
            bg.addColorStop(0,'#25457a');bg.addColorStop(.65,'#f2ac82');bg.addColorStop(1,'#f48360');
            ctx.fillStyle=bg;ctx.fillRect(0,0,c.width,c.height);
            ctx.fillStyle='#ffedbc';ctx.beginPath();ctx.arc(1150,545,196,0,7);ctx.fill();
            for(let k=0;k<4;k++){
                ctx.fillStyle=['#bb7182','#854f78','#4e3a6c','#192647'][k];
                ctx.beginPath();ctx.moveTo(0,1200);
                for(let i=0;i<=2048;i++)ctx.lineTo(i,660+120*k+100*Math.cos(i*.004+2*k)+45*Math.sin(i*.009+k));
                ctx.lineTo(2048,1200);ctx.fill();
            }
            const pixels=ctx.getImageData(0,0,2048,1200);
            for(let i=0;i<pixels.data.length;i+=4)pixels.data[i]+=Math.floor(Math.random()*10)-5;
            ctx.putImageData(pixels,0,0);
            return c.toDataURL().split(',')[1];
        }),'base64');
        assert.ok(buffer.length>1048576);
        async function choose(x,y,file={name:'large.png',mimeType:'image/png',buffer}){
            const chooser=page.waitForEvent('filechooser',{timeout:5000});
            await page.mouse.move(x,y);await wait(180);
            await page.mouse.click(x,y,{delay:120});
            await (await chooser).setFiles(file);
            await frame.locator('body.ready').waitFor({state:'attached',timeout:12000});
            await wait(300);
        }
        await click(26,26);await click(95,256);
        await click(552,359);await page.keyboard.insertText('Sunset');
        await shot('new-channel');
        await choose(434,359);
        await shot('desktop');
        await page.keyboard.press('Escape');
        await page.waitForSelector(selector,{state:'detached'});
        assert.deepEqual(writes,[]);
        await wait(420);
        await choose(434,359);
        const rect=await frame.locator('#frame').boundingBox();
        await page.mouse.move(rect.x+rect.width,rect.y+rect.height);
        await page.mouse.down();await page.mouse.move(rect.x+rect.width-95,rect.y+rect.height-95,{steps:6});await page.mouse.up();
        await frame.locator('#rotate').click();
        await frame.locator('#mirror').click();
        await page.setViewportSize({width:375,height:760});await wait(450);
        await frame.locator('#reset').click();
        await shot('mobile');
        const session=await page.context().newCDPSession(page);
        const touch=(type,...xs)=>session.send('Input.dispatchTouchEvent',{type,touchPoints:xs.map((x,id)=>({x,y:320,id}))});
        await touch('touchStart',135,235);
        await touch('touchMove',90,280);await touch('touchMove',75,295);await touch('touchEnd');
        await wait(120);
        assert.ok(Number(await frame.locator('#zoom').inputValue())>0,'pinch should zoom in');
        const plane=frame.locator('#plane'),before=await plane.boundingBox();
        await touch('touchStart',245);await touch('touchMove',155);await touch('touchMove',85);await touch('touchEnd');
        assert.ok((await plane.boundingBox()).x<before.x,'pan should move the photo');
        await frame.locator('#reset').click();
        await page.setViewportSize({width:1152,height:794});await wait(480);
        await frame.locator('#apply').click();
        await page.waitForSelector(selector,{state:'detached'});await wait(600);
        assert.deepEqual(writes,[]);
        await shot('draft');
        const created=page.waitForResponse(r=>r.url()===api+'channels'&&r.request().method()==='POST',{timeout:8000});
        await click(732,495);
        const response=await created;
        assert.ok(response.ok());
        const {picture,title}=response.request().postDataJSON();
        assert.equal(title,'Sunset');
        const bytes=Buffer.from(picture,'base64');
        assert.ok(bytes.length<=1048576);
        const dims=await page.evaluate(async data=>{
            const img=new Image();img.src='data:image/png;base64,'+data;await img.decode();
            return [img.naturalWidth,img.naturalHeight];
        },picture);
        assert.equal(dims[0],dims[1]);assert.ok(dims[0]>0&&dims[0]<=800);
        console.log('PASS source',buffer.length,'output',bytes.length,dims);
        await wait(1100);
        await click(26,26);await click(95,415);await shot('settings');
        await click(480,123);await shot('profile');
        await click(530,345);await page.keyboard.insertText('Draft');await wait(500);
        // A phone JPEG with EXIF orientation 6 should open upright (portrait).
        const jpeg=Buffer.from(await page.evaluate(()=>{
            const c=document.createElement('canvas');c.width=1600;c.height=1000;
            const ctx=c.getContext('2d');
            ctx.fillStyle='#df5842';ctx.fillRect(0,0,800,1000);
            ctx.fillStyle='#3a986f';ctx.fillRect(800,0,800,1000);
            return c.toDataURL('image/jpeg').split(',')[1];
        }),'base64');
        const orientation=Buffer.from('ffe1002245786966000049492a0008000000010012010300010000000600000000000000','hex');
        await choose(477,226,{name:'camera.jpeg',mimeType:'image/jpeg',
            buffer:Buffer.concat([jpeg.subarray(0,2),orientation,jpeg.subarray(2)])});
        const upright=await frame.locator('#plane').boundingBox();
        assert.ok(upright.height>upright.width);
        await frame.locator('#rotate').click();await frame.locator('#mirror').click();
        const saved=page.waitForResponse(r=>r.url()===api+'settings/avatar'&&r.request().method()==='POST',{timeout:8000});
        await frame.locator('#apply').click();
        assert.ok((await saved).ok());
        await wait(950);await shot('profile-done');
        assert.deepEqual(writes,[api+'channels',api+'settings/avatar']);
        const avatar=await page.request.get(api+'avatars/avatarqa');
        assert.ok(avatar.ok());assert.ok((await avatar.body()).length<=1048576);
        assert.equal(avatar.headers()['content-type'],'image/jpeg');
        console.log('PASS profile JPEG orientation, rotate, flip and upload');
        await click(746,52);await click(1087,26);await wait(400);
        await shot('channel-info');
        await click(974,177);await shot('edit-photo');
        const transparent=await page.evaluate(()=>{
            const c=document.createElement('canvas');c.width=800;c.height=600;
            const ctx=c.getContext('2d');ctx.fillStyle='#2eafd0';ctx.fillRect(280,155,255,285);
            return c.toDataURL('image/webp').split(',')[1];
        });
        await choose(489,394,{name:'alpha.webp',mimeType:'image/webp',buffer:Buffer.from(transparent,'base64')});
        const update=page.waitForResponse(r=>r.url().endsWith('/avatar')&&r.request().method()==='PUT',{timeout:8000});
        await frame.locator('#apply').click();
        const result=await update;
        assert.ok(result.ok());
        const square=result.request().postDataJSON().picture;
        assert.ok(Buffer.from(square,'base64').length<=1048576);
        const alpha=await page.evaluate(async data=>{
            const image=new Image();image.src='data:image/png;base64,'+data;await image.decode();
            const ctx=document.createElement('canvas').getContext('2d');ctx.drawImage(image,0,0);
            return [image.naturalWidth,image.naturalHeight,ctx.getImageData(0,0,1,1).data[3]];
        },square);
        assert.deepEqual(alpha,[600,600,0]);
        console.log('PASS channel avatar change, WebP transparency and no upscaling');
        assert.deepEqual(errors,[]);
    }catch(error){
        await page.screenshot({path:'data/avatar-failure.png'});
        throw error;
    }
}
(async()=>{
    const browser=await chromium.launch({channel:'chrome',headless:true});
    try{await run(browser)}finally{await browser.close()}
})().catch(error=>{console.error(error);process.exitCode=1});
