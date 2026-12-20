export const language = () => navigator.language;
export const address = () => location.origin;
export const query = () => location.search;
function transaction(key, value) {
    return new Promise((resolve, reject) => {
        const open = indexedDB.open('duchat-client', 1);
        open.onupgradeneeded = () => open.result.createObjectStore('state');
        open.onerror = () => reject(open.error);
        open.onsuccess = () => {
            const db = open.result;
            const tx = db.transaction('state', value === undefined ? 'readonly' : 'readwrite');
            const store = tx.objectStore('state');
            const operation = value === undefined ? store.get(key) : value ? store.put(value,key) : store.delete(key);
            tx.oncomplete = () => { db.close(); resolve(operation.result || ''); };
            tx.onabort = () => { db.close(); reject(tx.error); };
        };
    });
}
export const read = key => transaction(key);
export async function save(key,value) { await transaction(key,value); }
export async function push(key) {
    if (!navigator.serviceWorker || !window.PushManager) return '';
    if (key && (await Notification.requestPermission()) !== 'granted') return '';
    const worker = await navigator.serviceWorker.register('/chat-push-sw.js', { scope:'/push/' });
    if (!worker.active) await new Promise((resolve,reject) => {
        const pending = worker.installing || worker.waiting;
        if (!pending) { reject(new Error('Service worker unavailable')); return; }
        pending.onstatechange = () => {
            if (pending.state === 'activated') resolve();
            if (pending.state === 'redundant') reject(new Error('Service worker installation failed'));
        };
    });
    let sub = await worker.pushManager.getSubscription();
    if (!key) { if (sub) await sub.unsubscribe(); return ''; }
    if (!sub) sub = await worker.pushManager.subscribe({ userVisibleOnly:true, applicationServerKey:key });
    return JSON.stringify(sub.toJSON());
}

let context;
export function notify() {
    if (!window.AudioContext) return;
    context ??= new AudioContext();
    if (context.state !== 'running') return;
    const sound = context.createOscillator(), gain = context.createGain();
    gain.gain.value = .09;
    gain.gain.exponentialRampToValueAtTime(.001, context.currentTime + .14);
    sound.connect(gain).connect(context.destination);
    sound.start();
    sound.stop(context.currentTime + .15);
}
let capture, playback;

export function voiceCancel() {
    const session = capture;
    capture = null;
    if (session?.recorder?.state === 'recording') session.recorder.stop();
    session?.stream?.getTracks().forEach(track => track.stop());
}

export async function voiceStart() {
    voiceCancel();
    const session = capture = {};
    try {
        const stream = session.stream = await navigator.mediaDevices.getUserMedia({audio: true});
        if (capture !== session || document.hidden) {
            stream.getTracks().forEach(track => track.stop());
            throw new Error('Recording cancelled');
        }
        const recorder = session.recorder = new MediaRecorder(stream);
        session.parts = [];
        recorder.ondataavailable = e => { if (e.data.size) session.parts.push(e.data); };
        session.done = new Promise(resolve => { recorder.onstop = resolve; });
        recorder.start();
    } catch (error) {
        if (capture === session) voiceCancel();
        throw error;
    }
}

export async function voiceFinish() {
    const session = capture;
    if (!session?.recorder) throw new Error('No active recorder');
    voiceCancel();
    await session.done;
    const bytes = await new Blob(session.parts).arrayBuffer();
    const buffer = await new OfflineAudioContext(1, 1, 16000).decodeAudioData(bytes);
    const samples = buffer.getChannelData(0);
    const pcm = new DataView(new ArrayBuffer(Math.min(samples.length, 960000) * 2));
    for (let i = 0; i < pcm.byteLength / 2; ++i)
        pcm.setInt16(i * 2, Math.max(-32768, Math.min(32767, Math.round(samples[i] * 32768))), true);
    const view = new Uint8Array(pcm.buffer);
    let raw = '';
    for (let i = 0; i < view.length; i += 8192) raw += String.fromCharCode(...view.subarray(i, i + 8192));
    return btoa(raw);
}

export function voiceStop() {
    if (playback?.buffer) playback.stop();
    playback = null;
}

export async function voicePlay(data) {
    voiceStop();
    context ??= new AudioContext();
    const node = playback = context.createBufferSource();
    await context.resume();
    const raw = Uint8Array.from(atob(data), ch => ch.charCodeAt(0));
    node.buffer = await context.decodeAudioData(raw.buffer);
    if (node !== playback) return;
    node.connect(context.destination);
    try {
        await new Promise(resolve => { node.onended = resolve; node.start(); });
    } finally {
        node.disconnect();
        if (node === playback) playback = null;
    }
}

document.addEventListener('visibilitychange', () => {
    if (document.hidden) { voiceCancel(); voiceStop(); }
});
