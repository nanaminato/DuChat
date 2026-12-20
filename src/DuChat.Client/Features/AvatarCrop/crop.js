'use strict';
const $=id=>document.getElementById(id);
const {words,platform}=config;
const stage=$('stage'),photo=$('photo'),slider=$('zoom'),apply=$('apply');
document.documentElement.lang=config.language;
for(const [id,key] of Object.entries({cancel:'Cancel',apply:'SetAvatar',mirror:'MirrorAvatar',rotate:'MediaRotate',
    reset:'ResetZoom',stage:'CropAvatar',zoom:'AvatarZoom'})){
    $(id).title=words[key];
    $(id).setAttribute('aria-label',words[key]);
}
$('cancel').textContent=words.Cancel;
apply.textContent=words.SetAvatar;
function send(value){
    if(platform==='web')parent.postMessage(value,'*');
    else if(window.chrome?.webview)chrome.webview.postMessage(value);
    else window.unoWebView.postMessage(JSON.stringify(value));
}

// Selection coordinates are in decoded, oriented pixels. CSS pixels change
// independently when the window resizes, the device turns or the user zooms.
const clamp=(x,lo,hi)=>Math.max(lo,Math.min(hi,x));
let w,h,rotation,mirror,x,y,side,scale,left,originY,frameSize,drag;
const points=new Map();
const short=()=>Math.min(w,h);
const minimum=()=>Math.min(short(),Math.max(16,short()/12));
const touch=()=>platform==='android'||stage.clientWidth<600;
const ready=()=>document.body.classList.contains('ready');
function draw(keepCamera=false){
    if(!ready())return;
    const width=stage.clientWidth,height=stage.clientHeight;
    const pad=Math.min(width,height)>420?24:14;
    const areaW=Math.max(1,width-2*pad),areaH=Math.max(1,height-2*pad);
    side=clamp(side,minimum(),short());
    x=clamp(x,0,w-side);y=clamp(y,0,h-side);
    if(!keepCamera){
        const fit=touch()?Math.min(areaW,areaH):Math.min(areaW/w,areaH/h)*short();
        frameSize=Math.max(fit,Math.min(areaW,areaH)*.55);
        scale=frameSize/side;
        // Keep the entire source visible at 1x on desktop when possible.
        const margin=(space,extent,center)=>extent*scale<=space?(space-extent*scale)/2:
            clamp(space/2-center*scale,space-pad-extent*scale,pad);
        left=touch()?width/2-(x+side/2)*scale:margin(width,w,x+side/2);
        originY=touch()?height/2-(y+side/2)*scale:margin(height,h,y+side/2);
    }
    function rect(node,l,t,a,b){
        Object.assign(node.style,{left:l+'px',top:t+'px',width:a+'px',height:b+'px'});
    }
    rect($('plane'),left,originY,w*scale,h*scale);
    rect($('frame'),left+x*scale,originY+y*scale,side*scale,side*scale);
    photo.style.width=(rotation%2?h:w)*scale+'px';
    photo.style.height=(rotation%2?w:h)*scale+'px';
    photo.style.transform='translate(-50%,-50%) scaleX('+(mirror?-1:1)+') rotate('+rotation*90+'deg)';
    slider.value=short()===minimum()?0:1000*Math.log(short()/side)/Math.log(short()/minimum());
    slider.disabled=short()===minimum();
    $('ratio').textContent=+(short()/side).toFixed(1)+'×';
}
function reset(){
    if(!photo.naturalWidth)return;
    rotation=0;mirror=false;w=source.width;h=source.height;
    side=short();x=(w-side)/2;y=(h-side)/2;
    draw();
}
function zoom(next,cx=x+side/2,cy=y+side/2){
    const size=clamp(next,minimum(),short());
    x=cx+(x-cx)*size/side;y=cy+(y-cy)*size/side;
    side=size;draw();
}
$('cancel').onclick=()=>send('close');
$('reset').onclick=reset;
$('rotate').onclick=()=>{
    if(!ready())return;
    [x,y,w,h]=[h-y-side,x,h,w];
    rotation=(rotation+(mirror?3:1))%4;
    draw();
};
$('mirror').onclick=()=>{
    if(!ready())return;
    mirror=!mirror;x=w-x-side;draw();
};
slider.oninput=()=>{if(ready())zoom(short()*Math.pow(minimum()/short(),+slider.value/1000))};
apply.onclick=()=>{
    if(!ready()||apply.disabled)return;
    apply.disabled=true;
    const n=Math.round(side);
    send('crop:'+ [rotation,+mirror,clamp(Math.round(x),0,w-n),clamp(Math.round(y),0,h-n),n].join(','));
};
stage.onwheel=e=>{
    e.preventDefault();
    if(!ready()||!e.deltaY)return;
    zoom(side*(e.deltaY < 0 ? .87 : 1/.87),clamp((e.offsetX-left)/scale,x,x+side),clamp((e.offsetY-originY)/scale,y,y+side));
};
function corner(e){
    if(touch()||!ready())return null;
    const dx=e.offsetX-left-(x+side/2)*scale,dy=e.offsetY-originY-(y+side/2)*scale;
    const hit=v=>Math.abs(Math.abs(v)-side*scale/2)<Math.min(20,side*scale*.25);
    return hit(dx)&&hit(dy)?[Math.sign(dx),Math.sign(dy)]:null;
}
function pair(){
    const [a,b]=points.values();
    return {d:Math.max(1,Math.hypot(b.x-a.x,b.y-a.y)),cx:(a.x+b.x)/2,cy:(a.y+b.y)/2};
}
stage.onpointerdown=e=>{
    if(!ready()||e.button!==0||points.size===2)return;
    stage.setPointerCapture(e.pointerId);
    points.set(e.pointerId,{x:e.offsetX,y:e.offsetY});
    drag={x,y,side,scale,px:e.offsetX,py:e.offsetY,corner:corner(e),pan:touch()||w*scale>stage.clientWidth||h*scale>stage.clientHeight};
    if(points.size===2)drag.pair=pair();
};
stage.onpointermove=e=>{
    if(!ready())return;
    if(!points.has(e.pointerId)){
        const c=corner(e);
        stage.style.cursor=c?(c[0]===c[1]?'nwse-resize':'nesw-resize'):'move';
        return;
    }
    points.set(e.pointerId,{x:e.offsetX,y:e.offsetY});
    const dx=(e.offsetX-drag.px)/drag.scale,dy=(e.offsetY-drag.py)/drag.scale;
    if(points.size===2){
        const p=pair(),base=drag.pair;
        side=clamp(drag.side*base.d/p.d,minimum(),short());
        x=drag.x+(drag.side-side)/2-(p.cx-base.cx)/drag.scale;
        y=drag.y+(drag.side-side)/2-(p.cy-base.cy)/drag.scale;
        draw();
    }else if(drag.corner){
        const [sx,sy]=drag.corner;
        const ax=drag.x+(sx<0?drag.side:0),ay=drag.y+(sy<0?drag.side:0);
        side=clamp(drag.side+(dx*sx+dy*sy)/2,Math.max(minimum(),Math.min(48/scale,drag.side)),
            Math.min(sx<0?ax:w-ax,sy<0?ay:h-ay));
        x=ax-(sx<0?side:0);y=ay-(sy<0?side:0);
        draw(true);
    }else{
        x=drag.x+(drag.pan?-dx:dx);y=drag.y+(drag.pan?-dy:dy);
        draw(!drag.pan);
    }
};
stage.onlostpointercapture=stage.onpointercancel=stage.onpointerup=e=>{
    if(!points.delete(e.pointerId))return;
    if(points.size){
        const p=points.values().next().value;
        drag={x,y,side,scale,px:p.x,py:p.y,pan:true};
    }else if(drag.corner)draw();
};
addEventListener('resize',()=>{points.clear();draw()});
addEventListener('keydown',e=>{
    if(e.key==='Escape')send('close');
    else if(!ready()||e.target.tagName==='BUTTON'&&['Enter',' '].includes(e.key))return;
    else if(e.key==='Enter')apply.click();
    else if(e.key==='+'||e.key==='=')zoom(side*.85);
    else if(e.key==='-')zoom(side/.85);
    else if(e.key==='0')reset();
    else if(e.key.toLowerCase()==='r')$('rotate').click();
    else if(e.key.startsWith('Arrow')&&e.target!==slider){
        const step=Math.max(1,side/(e.shiftKey?20:200));
        x+=step*((e.key==='ArrowRight')-(e.key==='ArrowLeft'));
        y+=step*((e.key==='ArrowDown')-(e.key==='ArrowUp'));
        draw();
    }else return;
    e.preventDefault();
});
let source,url;
const chunks=[];
window.receiveMedia=data=>{
    if(data.action==='chunk'){
        const bin=atob(data.data),bytes=new Uint8Array(bin.length);
        for(let i=0;i<bin.length;i++)bytes[i]=bin.charCodeAt(i);
        chunks.push(bytes);
    }else if(data.action==='loaded'){
        source=data;
        url=URL.createObjectURL(new Blob(chunks,{type:chunks[0][0]===137?'image/png':'image/jpeg'}));
        chunks.length=0;
        photo.onerror=()=>send('error');
        photo.onload=()=>{
            document.body.classList.add('ready');
            $('backdrop').src=url;
            reset();apply.disabled=false;stage.focus();
        };
        photo.src=url;
    }
};
if(platform==='web')addEventListener('message',e=>{if(e.source===parent)window.receiveMedia(e.data)});
addEventListener('pagehide',()=>{if(url)URL.revokeObjectURL(url)});
send('ready');
