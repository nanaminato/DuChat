const $ = id => document.getElementById(id);
const [mode,token,lang] = location.hash.slice(1).split('/');
history.replaceState(null,'',location.pathname);
const words = {
 'zh-CN':'正在连接|等待对方接听|加入通话|麦克风|摄像头|扬声器|设备|挂断|通话结束|当前设备无法播放|请检查设备和权限后重试|已连接|关闭|点击播放|语音通话|视频通话',
 'zh-TW':'正在連線|等待對方接聽|加入通話|麥克風|攝影機|喇叭|裝置|掛斷|通話結束|此裝置無法播放|請檢查裝置和權限後再試|已連線|關閉|點擊播放|語音通話|視訊通話',
 en:'Connecting|Ringing…|Join call|Microphone|Camera|Speakers|Devices|End|Call ended|Cannot play this media|Check your devices and permissions|Connected|Close|Tap to play|Voice call|Video call',
 ja:'接続中|呼び出し中|通話に参加|マイク|カメラ|スピーカー|デバイス|切断|通話が終了しました|再生できません|デバイスと権限を確認してください|接続済み|閉じる|タップして再生|音声通話|ビデオ通話',
 es:'Conectando|Llamando…|Unirse|Micrófono|Cámara|Altavoces|Dispositivos|Colgar|Llamada finalizada|No se puede reproducir|Revisa tus dispositivos y permisos|Conectado|Cerrar|Pulsa para reproducir|Llamada de voz|Videollamada'
};
const t = (words[lang] || words.en).split('|');
document.documentElement.lang=lang||'en';
const remote=$('remote'), local=$('self'), status=$('status'), call=mode==='call';
const post=(path,body,keepalive=false)=>fetch('/api/chat/live/'+path,{method:'POST',keepalive,
 headers:{'Content-Type':'application/json','X-DuChat':'1'},body:JSON.stringify({token,...body})});
let pc, stream, mediaUrl, stopped=false, started=0, timer, ready=false, offered=false, video=false, answerer=false;
const outgoing=[], candidates=[];
function button(id,label,fn){const b=$(id); b.hidden=false; b.textContent=label; b.onclick=fn; return b}
function stop(){
 if(stopped)return;
 stopped=true;clearTimeout(timer);pc?.close();stream?.getTracks().forEach(track=>track.stop());
 remote.pause();remote.srcObject=null;local.srcObject=null;
 if(mediaUrl) URL.revokeObjectURL(mediaUrl);
 if(call) post('signal',{end:true},true).catch(()=>{});
}
function closePage(){
 stop();
 if(parent!==window)parent.postMessage('duchat-live-close',location.origin);
 else {window.close();document.querySelector('main').hidden=true;document.querySelector('footer').hidden=true;$('devices').hidden=true;status.textContent=call?t[8]:t[12]}
}
$('exit').onclick=closePage;
addEventListener('pagehide',stop);
async function play(){
 $('mark').hidden=true;
 const r=await post('play',{});
 if(!r.ok)throw Error();
 mediaUrl=URL.createObjectURL(await r.blob());
 if(mode==='gif'){
   $('gif').hidden=false;$('gif').src=mediaUrl;remote.hidden=true;status.textContent='GIF';
 }else{
   remote.controls=true;remote.src=mediaUrl;status.textContent='';
   remote.onerror=()=>status.textContent=t[9];
   try{await remote.play()}catch{status.textContent=t[13]}
 }
}
async function devices(){
 const host=$('devices');host.replaceChildren();
 const available=await navigator.mediaDevices.enumerateDevices();
 for(const [kind,label] of [['audioinput',t[3]],['videoinput',t[4]],['audiooutput',t[5]]]){
   if(kind==='videoinput'&&!video || kind==='audiooutput'&&!remote.setSinkId)continue;
   const choices=available.filter(d=>d.kind===kind && d.deviceId);
   if(!choices.length)continue;
   const wrap=document.createElement('label'),select=document.createElement('select');
   wrap.textContent=label;
   for(const d of choices)select.add(new Option(d.label||label,d.deviceId));
   const track=stream.getTracks().find(x=>kind===x.kind+'input');
   select.value=track?.getSettings().deviceId || remote.sinkId || choices[0].deviceId;
   select.onchange=async()=>{
     select.disabled=true;
     try{
       if(kind==='audiooutput')await remote.setSinkId(select.value);
       else {
         const old=stream.getTracks().find(x=>kind===x.kind+'input');
         const next=(await navigator.mediaDevices.getUserMedia({[old.kind]:{deviceId:{exact:select.value}}})).getTracks()[0];
         if(stopped){next.stop();return}
         next.enabled=old.enabled;
         try{await pc.getSenders().find(s=>s.track===old).replaceTrack(next)}catch(e){next.stop();throw e}
         old.stop();stream.removeTrack(old);stream.addTrack(next);local.srcObject=stream;
       }
     }catch{status.textContent=t[10]}finally{select.disabled=false}
   };
   wrap.append(select);host.append(wrap);
 }
}
async function start(){
 $('start').disabled=true;
 try{
   stream=await navigator.mediaDevices.getUserMedia({audio:true,video});
   if(stopped){stream.getTracks().forEach(x=>x.stop());return}
   pc=new RTCPeerConnection({iceServers:[]});
   pc.onicecandidate=e=>{if(e.candidate)outgoing.push({candidate:e.candidate.toJSON()})};
   pc.ontrack=e=>{remote.srcObject=e.streams[0];remote.play().catch(()=>{remote.controls=true})};
   pc.onconnectionstatechange=()=>{
     if(pc.connectionState==='connected'){started=Date.now();$('mark').hidden=video}
     if(pc.connectionState==='failed')finish();
   };
   stream.getTracks().forEach(track=>pc.addTrack(track,stream));
   if(video){local.hidden=false;local.srcObject=stream}
   for(const [id,kind,label] of [['mic','audio',t[3]],['camera','video',t[4]]]){
     if(kind==='video'&&!video)continue;
     const b=button(id,label,()=>{const tr=stream.getTracks().find(x=>x.kind===kind);tr.enabled=!tr.enabled;b.classList.toggle('active',tr.enabled);b.setAttribute('aria-pressed',tr.enabled)});
     b.classList.add('active');b.setAttribute('aria-pressed','true');
   }
   button('options',t[6],()=>{const host=$('devices');host.hidden=!host.hidden;if(!host.hidden)devices().catch(()=>status.textContent=t[10])});
   $('start').hidden=true;ready=true;
   status.textContent=t[0];
 }catch{stream?.getTracks().forEach(x=>x.stop());status.textContent=t[10];$('start').disabled=false}
}
function finish(){
 stop();status.textContent=t[8];$('devices').hidden=true;
 document.querySelector('footer').replaceChildren();$('mark').hidden=false;local.hidden=true;
}
const inbox=[];
async function tick(){
 if(stopped)return;
 try{
   const data=outgoing.shift();
   const response=await post('signal',{data:data?JSON.stringify(data):null});
   if(!response.ok){finish();return}
   const state=await response.json();
   if(stopped)return;
   video=state.video;answerer=!state.caller;
   if(!ready && $('start').hidden){
     button('start',t[2],start);button('end',t[7],closePage);
     status.textContent=video?t[15]:t[14];
   }
   if(ready && !state.connected)status.textContent=t[1];
   if(state.connected&&ready&&!answerer&&!offered){
     offered=true;await pc.setLocalDescription(await pc.createOffer());outgoing.unshift({description:pc.localDescription});
   }
   inbox.push(...state.pending);
   while(ready&&inbox.length){
     const signal=JSON.parse(inbox.shift());
     if(signal.candidate)candidates.push(signal.candidate);
     if(signal.description){
       await pc.setRemoteDescription(signal.description);
       if(answerer){
         await pc.setLocalDescription(await pc.createAnswer());outgoing.unshift({description:pc.localDescription});
       }
     }
     if(pc.remoteDescription)while(candidates.length)await pc.addIceCandidate(candidates.shift());
   }
   if(started){const seconds=Math.floor((Date.now()-started)/1000);status.textContent=t[11]+' · '+Math.floor(seconds/60)+':'+String(seconds%60).padStart(2,'0')}
   timer=setTimeout(tick,outgoing.length?10:started?1800:650);
 }catch{finish()}
}
status.textContent=t[0];$('exit').setAttribute('aria-label',t[12]);
if(call)tick();else play().catch(()=>{status.textContent=t[9]});
