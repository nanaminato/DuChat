'use strict';
const $ = id => document.getElementById(id);
const {platform,words:t} = config;
const web = platform === 'web';
document.documentElement.lang = config.language;
document.body.classList.toggle('reduce',config.reduce);
function send(command) {
    if (web) parent.postMessage(command,'*');
    else if (window.duchatViewer) window.duchatViewer.send(command);
    else if (window.chrome?.webview) chrome.webview.postMessage(command);
    else window.unoWebView.postMessage(JSON.stringify(command));
}
const paths = {
    close:'M6 6l12 12M18 6L6 18', back:'M20 12H4l8-8M4 12l8 8',
    prev:'M15 5l-7 7 7 7', next:'M9 5l7 7-7 7',
    fullscreen:'M9 4H4v5m11-5h5v5M4 15v5h5m11-5v5h-5',
    restore:'M4 9h5V4m6 0v5h5M9 20v-5H4m11 5v-5h5',
    save:'M12 3v12l-5-5m5 5 5-5M4 15v4q0 2 2 2h12q2 0 2-2v-4',
    locate:'M20 11v6a2 2 0 0 1-2 2H9l-5 3V6a2 2 0 0 1 2-2h5M11 13 21 3m-7 0h7v7',
    forward:'M14 5l8 7-8 7v-4Q6 14 2 20 3 10 14 9Z',
    in:'M16 16l5 5M4 10a6.5 6.5 0 1 0 13 0 6.5 6.5 0 1 0-13 0 M7.5 10h6M10.5 7v6',
    out:'M16 16l5 5M4 10a6.5 6.5 0 1 0 13 0 6.5 6.5 0 1 0-13 0 M7.5 10h6',
    rotate:'M4 10a8 8 0 1 1 1 7M4 4v6h6',
    play:'M6 4l13 8-13 8Z',pause:'M8 5v14m8-14v14',
    sound:'M3 9h4l5-4v14l-5-4H3ZM16 8q4 4 0 8m3-11q7 7 0 14',
    muted:'M3 9h4l5-4v14l-5-4H3ZM16 9l6 6m0-6-6 6'
};
function label(id,text,icon) {
    const node=$(id);
    node.title=text;
    node.setAttribute('aria-label',text);
    if(icon) node.innerHTML='<svg aria-hidden="true" viewBox="0 0 24 24"><path d="'+paths[icon]+'"/></svg>';
}
for(const [id,key] of Object.entries({close:'Close',back:'Close',prev:'MediaPrevious',next:'MediaNext',save:'Download',
    forward:'Forward',locate:'GoMessage',rotate:'MediaRotate',in:'ZoomIn',out:'ZoomOut'})) label(id,t[key],id);
for(const [id,key] of Object.entries({byline:'GoMessage',reset:'ResetZoom',volume:'MediaVolume',speed:'MediaSpeed',seek:'MediaPosition'}))
    label(id,t[key]);
$('error').firstElementChild.textContent=t.MediaOpenError;
$('preparing').textContent=t.MediaPreparing;
$('retry').textContent=t.Retry;
label('startVideo',t.MediaPlay,'play');
$('startVideo').onclick=play;
let item,media,url,chunks=[],frozen,volume=1,muted=false,rate=1,full=config.fullscreen;
let zoom=1,angle=0,x=0,y=0,fitWidth=1,fitHeight=1;
let timeout,clickTimer,lastTap;
const stage=$('stage'),content=$('content'),seek=$('seek');
const isVideo=()=>media?.tagName==='VIDEO';
const isGif=()=>item?.mime==='image/gif';
const clamp=(n,min,max)=>Math.min(max,Math.max(min,n));
const pointers=new Map();
function wake() {
    document.body.classList.remove('quiet');
    clearTimeout(timeout);
    if (pointers.size || !$('error').hidden || !media || (isVideo() && media.paused)) return;
    timeout=setTimeout(()=>document.body.classList.add('quiet'),2600);
}
function showFull(value) {
    full=value;
    label('fullscreen',full?t.MediaRestore:t.MediaFull,full?'restore':'fullscreen');
}
showFull(full);
$('fullscreen').hidden=platform==='android'||(web&&!document.fullscreenEnabled);
async function fullscreen() {
    if (platform==='android') return zoomAt(zoom>1?1:2);
    if (!web) return send('fullscreen');
    if (document.fullscreenElement) await document.exitFullscreen();
    else await document.documentElement.requestFullscreen().catch(()=>{});
}
document.addEventListener('fullscreenchange',()=>showFull(!!document.fullscreenElement));
function dispose() {
    clearTimeout(timeout); clearTimeout(clickTimer);
    lastTap=null;pointers.clear();
    $('startVideo').hidden=true;
    const previous=media;
    media=frozen=null;
    if (previous?.tagName==='VIDEO') {
        previous.pause(); previous.removeAttribute('src'); previous.load();
    }
    content.replaceChildren();
    if(url?.startsWith('blob:'))URL.revokeObjectURL(url);
    url=null;chunks=[];
}
function loading(data) {
    $('preparing').hidden=true;
    dispose();
    item=data;
    $('title').textContent=data.name;
    $('count').textContent=data.count>1?(data.index+1)+' / '+data.count:'';
    $('author').textContent=data.author;
    $('date').textContent=data.date;
    $('caption').textContent=data.caption;
    $('caption').scrollTop=0;
    $('prev').hidden=data.index===0;
    $('next').hidden=data.index+1===data.count;
    for (const id of ['locate','save','forward']) $(id).hidden=!data.message;
    $('byline').disabled=!data.message;
    $('transport').hidden=$('motion').hidden=$('tools').hidden=$('error').hidden=true;
    document.body.classList.remove('video','moving','drag');
    $('busy').hidden=false;
    zoom=1; angle=x=y=0;
    wake();
}
function fail() {
    if (window.duchatViewer) send('rendered');
    dispose();
    $('error').hidden=false;
    $('transport').hidden=$('tools').hidden=$('busy').hidden=true;
    wake();
}
function fit() {
    if(!media)return;
    const w=media.naturalWidth||media.videoWidth, h=media.naturalHeight||media.videoHeight;
    if(!w||!h)return;
    const rotated=angle%180!==0;
    const scale=Math.min(innerWidth/(rotated?h:w), innerHeight/(rotated?w:h));
    fitWidth=w*scale;fitHeight=h*scale;
    transform();
}
function transform(){
    const rotated=angle%180!==0;
    const dx=Math.max(0,((rotated?fitHeight:fitWidth)*zoom-innerWidth)/2);
    const dy=Math.max(0,((rotated?fitWidth:fitHeight)*zoom-innerHeight)/2);
    x=clamp(x,-dx,dx); y=clamp(y,-dy,dy);
    for (const node of [media,frozen]) if(node) {
        node.style.width=fitWidth+'px';
        node.style.height=fitHeight+'px';
        node.style.transform='translate('+x+'px,'+y+'px) rotate('+angle+'deg) scale('+zoom+')';
    }
    $('reset').textContent=Math.round(zoom*100)+'%';
    $('out').disabled=zoom<=1;
    $('in').disabled=zoom>=8;
    document.body.classList.toggle('drag',zoom>1);
}
function zoomAt(value,px=innerWidth/2,py=innerHeight/2) {
    const next=clamp(value,1,8), k=next/zoom;
    x=x*k+(px-innerWidth/2)*(1-k); y=y*k+(py-innerHeight/2)*(1-k);
    zoom=next;transform();wake();
}
function toggleGif() {
    if(!isGif()||!media?.naturalWidth)return;
    if(frozen) {
        frozen.remove();frozen=null;
        media.hidden=false;
    } else {
        const canvas=document.createElement('canvas');
        const scale=Math.min(1,2048/Math.max(media.naturalWidth,media.naturalHeight));
        canvas.width=Math.max(1,media.naturalWidth*scale);canvas.height=Math.max(1,media.naturalHeight*scale);
        canvas.getContext('2d').drawImage(media,0,0,canvas.width,canvas.height);
        media.hidden=true;content.append(canvas);frozen=canvas;
        transform();
    }
    label('motion',frozen?t.MediaPlay:t.MediaPause,frozen?'play':'pause');
}
function syncSound(){
    if(!isVideo())return;
    media.volume=volume;
    media.muted=muted;
    $('volume').value=muted?0:volume;
    $('volume').style.setProperty('--fill',$('volume').value*100+'%');
    label('sound',muted||!volume?t.MediaVolume:t.MediaMute,muted||!volume?'muted':'sound');
}
function sound() {
    if(!volume){volume=.7;muted=false}
    else muted=!muted;
    syncSound();
}
function clock(n) {
    if(!Number.isFinite(n))return '–:––';
    return Math.floor(n/60)+':'+String(Math.floor(n%60)).padStart(2,'0');
}
function progress() {
    if(!isVideo())return;
    const duration=media.duration, now=media.currentTime;
    const valid=Number.isFinite(duration)&&duration>0;
    seek.disabled=!valid;
    seek.max=valid?duration:1;
    seek.value=valid?now:0;
    seek.style.setProperty('--fill',(valid?100*now/duration:0)+'%');
    $('clock').textContent=clock(now);
    $('duration').textContent=clock(duration);
}
function state() {
    if(!isVideo())return;
    $('startVideo').hidden=!media.paused||media.readyState<1;
    label('play',media.paused?t.MediaPlay:t.MediaPause,media.paused?'play':'pause');
    wake();
}
function play(){
    if(isGif()) return toggleGif();
    if(!isVideo())return;
    if(media.paused)media.play().catch(state);
    else media.pause();
}
function loaded(type, source) {
    item.mime=type;
    const video=type.startsWith('video/');
    const node=media=document.createElement(video?'video':'img');
    node.draggable=false;
    node.onerror=()=>{if(media===node)fail()};
    if(video) {
        document.body.classList.add('video');
        node.playsInline=true;
        // Android WebView may draw a huge built-in poster underneath our own play control.
        if (platform === 'android') {
            node.style.opacity='0';
            node.addEventListener('playing',()=>node.style.opacity='1',{once:true});
        }
        node.preload='metadata';
        node.referrerPolicy='no-referrer';
        node.onloadedmetadata=()=>{
            if(media!==node)return;
            if (window.duchatViewer) send("rendered");
            fit();progress();
            $('transport').hidden=false;
            $('busy').hidden=true;
            node.playbackRate=rate;
            syncSound();state();
            node.play().catch(state);
        };
        node.onwaiting=()=>{if(media===node)$('busy').hidden=false};
        node.oncanplay=node.onplaying=()=>{if(media===node){$('busy').hidden=true;state()}};
        node.onpause=node.onplay=node.onended=state;
        node.ontimeupdate=node.ondurationchange=progress;
    } else {
        node.alt=item.name;
        node.onload=()=>{
            if(media!==node)return;
            $('busy').hidden=true;
            $('tools').hidden=false;
            fit();wake();
            if (window.duchatViewer) requestAnimationFrame(()=>{if (media===node) send('rendered')});
            if(isGif()){
                $('motion').hidden=false;
                label('motion',t.MediaPause,'pause');
                if(!item.animate)toggleGif();
            }
        };
    }
    content.append(node);
    url=source||URL.createObjectURL(new Blob(chunks,{type}));
    chunks=[];
    node.src=url;
}
function navigate(direction) {
    if(item && !$(direction).hidden)send(direction);
}
function save(){
    // A video URL can represent a converted MP4. Save the message's original.
    if(!web||!url||isVideo())return send('save');
    const link=document.createElement('a');
    link.href=url; link.download=item.name; link.click();
}
const actions={
    close:()=>send('close'),back:()=>send('close'),fullscreen,save,forward:()=>send('forward'),
    prev:()=>navigate('prev'),next:()=>navigate('next'),retry:()=>send('retry'),
    locate:()=>send('locate'),byline:()=>send('locate'),
    rotate:()=>{angle=(angle+90)%360;x=y=0;fit()},
    in:()=>zoomAt(zoom*1.4),out:()=>zoomAt(zoom/1.4),reset:()=>{x=y=angle=0;zoomAt(1);fit()},
    play,sound,motion:toggleGif,
    speed:()=>{
        if(!isVideo())return;
        const rates=[.5,.75,1,1.25,1.5,1.75,2];
        rate=media.playbackRate=rates[(rates.indexOf(rate)+1)%rates.length];
        $('speed').textContent=rate+'×';
    }
};
for(const [id,action] of Object.entries(actions))$(id).onclick=()=>{wake();action()};
$('volume').oninput=e=>{muted=false;volume=Number(e.target.value);syncSound()};
seek.oninput=()=>{if(isVideo())media.currentTime=Number(seek.value)};
function tap(e,wasQuiet){
    const now=performance.now(),touch=e.pointerType!=='mouse';
    if(lastTap&&now-lastTap.time<290&&Math.hypot(e.clientX-lastTap.x,e.clientY-lastTap.y)<32) {
        lastTap=null;clearTimeout(clickTimer);
        if(touch&&!isVideo())zoomAt(zoom>1?1:2.25,e.clientX,e.clientY);
        else if(platform!=='android')fullscreen();
        else play();
        return;
    }
    lastTap={time:now,x:e.clientX,y:e.clientY};
    clearTimeout(clickTimer);
    clickTimer=setTimeout(()=>{
        if(isVideo()) {
            if(touch&&!media.paused)document.body.classList.toggle('quiet',!wasQuiet);
            else play();
        }
        else if(touch)document.body.classList.toggle('quiet',!wasQuiet);
        else if(zoom===1&&media) {
            const rect=media.getBoundingClientRect();
            if(e.clientX<rect.left||e.clientX>rect.right||e.clientY<rect.top||e.clientY>rect.bottom)
                send('close');
        }
    },295);
}
let start,distance=0,multi=false,moved=false;
function pinch() {
    const [a,b]=pointers.values();
    return {distance:Math.max(2,Math.hypot(a.x-b.x,a.y-b.y)),x:(a.x+b.x)/2,y:(a.y+b.y)/2};
}
stage.onpointerdown=e=>{
    if(e.button!==0)return;
    stage.setPointerCapture(e.pointerId);
    pointers.set(e.pointerId,{x:e.clientX,y:e.clientY});
    clearTimeout(timeout);
    if(pointers.size===1){
        start={x:e.clientX,y:e.clientY,quiet:document.body.classList.contains("quiet")};moved=multi=false;
        document.body.classList.add('moving');
    } else {
        multi=true;distance=pinch().distance;clearTimeout(clickTimer);
    }
};
stage.onpointermove=e=>{
    const last=pointers.get(e.pointerId);
    if(!last)return;
    const px=e.clientX,py=e.clientY;
    pointers.set(e.pointerId,{x:px,y:py});
    if(pointers.size>1){
        const p=pinch();zoomAt(zoom*p.distance/distance,p.x,p.y);distance=p.distance;
    } else {
        if(Math.hypot(px-start.x,py-start.y)>6)moved=true;
        if(zoom>1){x+=px-last.x;y+=py-last.y;transform()}
    }
};
stage.onpointercancel=stage.onpointerup=e=>{
    if(!pointers.delete(e.pointerId)||pointers.size)return;
    document.body.classList.remove('moving');
    const dx=e.clientX-start.x,dy=e.clientY-start.y;
    if(e.type==='pointerup'&&!multi){
        if(!moved)tap(e,start.quiet);
        else if(zoom===1&&Math.abs(dx)>58&&Math.abs(dx)>Math.abs(dy)*1.5)
            navigate(dx<0?'next':'prev');
        else if(zoom===1&&dy>100&&Math.abs(dx)<dy/2&&e.pointerType!=='mouse')send('close');
    }
    wake();
};
stage.addEventListener('wheel',e=>{
    e.preventDefault();
    if(isVideo()){
        volume=clamp(volume-Math.sign(e.deltaY)*.05,0,1);muted=false;syncSound();wake();
    }else zoomAt(zoom*Math.exp(-clamp(e.deltaY,-240,240)*.002),e.clientX,e.clientY);
},{passive:false});
window.addEventListener('pointermove',e=>{if(e.pointerType==='mouse')wake()});
window.addEventListener('resize',fit);
window.addEventListener('pagehide',dispose);
document.addEventListener('visibilitychange',()=>{if(document.hidden&&isVideo())media.pause()});
document.addEventListener('contextmenu',e=>e.preventDefault());
window.addEventListener('keydown',e=>{
    if(e.key==='Enter'&&e.target.tagName==='BUTTON')return;
    if(e.target.tagName==='INPUT'&&['ArrowLeft','ArrowRight','ArrowUp','ArrowDown'].includes(e.key)) return;
    const key=e.key.toLowerCase();
    if(key==='escape') {
        if(web&&document.fullscreenElement)document.exitFullscreen();
        else send('close');
    }
    else if(key==='arrowleft'||key==='arrowright')navigate(key==='arrowleft'?'prev':'next');
    else if(key===' '||key==='k')play();
    else if(key==='m'&&isVideo())sound();
    else if(key==='f11'||key==='f'||key==='enter')fullscreen();
    else if(key==='='||key==='+'||key==='arrowup')actions.in();
    else if(key==='-'||key==='arrowdown')actions.out();
    else if(key==='0')actions.reset();
    else if(key==='r'&&!isVideo())actions.rotate();
    else if(key==='s'&&item?.message&&e.ctrlKey)save();
    else return;
    wake();e.preventDefault();e.stopPropagation();
});
window.receiveMedia=data=>{
    if(data.action==='pause'){if(isVideo())media.pause();return}
    if(data.action==='show')return loading(data);
    if(data.action==='fullscreen')return showFull(data.full);
    if(['in','out','play'].includes(data.action))return actions[data.action]();
    if(data.id!==item?.id)return;
    if(data.action==='preparing'){$('preparing').hidden=false;return}
    if(data.action==='loaded'||data.action==='error')$('preparing').hidden=true;
    if(data.action==='chunk') {
        const bin=atob(data.data);
        const bytes=new Uint8Array(bin.length);
        for(let i=0;i<bytes.length;i++)bytes[i]=bin.charCodeAt(i);
        chunks.push(bytes);
    }
    else if(data.action==='loaded')loaded(data.mime,data.url);
    else if(data.action==='error')fail();
};
if(web)addEventListener('message',e=>{if(e.source===parent)window.receiveMedia(e.data)});
document.addEventListener('focusin',wake);
window.focus();
send('ready');
