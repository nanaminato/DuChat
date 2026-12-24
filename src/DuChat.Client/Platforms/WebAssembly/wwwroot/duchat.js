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
// One IndexedDB transaction per page, including its synchronization cursor.
export function historyRange(from, to, limit, changes) {
    return new Promise((resolve, reject) => {
        const open = indexedDB.open('duchat-client', 1);
        open.onupgradeneeded = () => open.result.createObjectStore('state');
        open.onerror = () => reject(open.error);
        open.onsuccess = () => {
            const db = open.result;
            const tx = db.transaction('state', changes ? 'readwrite' : 'readonly');
            const store = tx.objectStore('state');
            const range = from === to ? null : IDBKeyRange.bound(from, to, false, true);
            const rows = [];
            let count = 0;
            tx.oncomplete = () => { db.close(); resolve(limit ? JSON.stringify(rows) : String(count)); };
            tx.onabort = () => { db.close(); reject(tx.error); };
            if (changes) {
                if (range) store.delete(range);
                for (const [key, value] of Object.entries(JSON.parse(changes))) {
                    if (value === null) store.delete(key);
                    else store.put(value, key);
                }
            } else if (!limit) {
                const request = store.count(range);
                request.onsuccess = () => { count = request.result; };
            } else {
                const request = store.openCursor(range, 'prev');
                request.onsuccess = () => {
                    const cursor = request.result;
                    if (!cursor) return;
                    rows.push(cursor.value);
                    if (rows.length < limit) cursor.continue();
                };
            }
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
// Keep the browser File alive only for the synchronous handoff. Never read clipboard
// contents in the background. The client checks the active target again before staging.
let incomingFile;
export function listenFiles(receive) {
    const filesOnly = e => e.dataTransfer?.types.includes('Files');
    const offer = (event, files, x) => {
        if (!files?.length) return;
        event.preventDefault();
        event.stopImmediatePropagation();
        incomingFile = files.length === 1 ? files[0] : null;
        try { receive(x, files[0].name || 'file'); }
        finally { incomingFile = null; }
    };
    const acceptFile = e => {
        if (!filesOnly(e)) return;
        e.preventDefault();
        e.stopImmediatePropagation();
        e.dataTransfer.dropEffect = 'copy';
    };
    window.addEventListener('dragenter', acceptFile, true);
    window.addEventListener('dragover', acceptFile, true);
    window.addEventListener('drop', e => offer(e, e.dataTransfer?.files, e.clientX / window.innerWidth), true);
    window.addEventListener('paste', e => {
        if (!e.clipboardData?.types.includes('text/plain')) offer(e, e.clipboardData?.files, -1);
    }, true);
}

const draftFiles = new Map();
let nextFile = 0;
function keepFile(file) {
    if (!file) return '';
    const id = String(++nextFile);
    draftFiles.set(id, file);
    return JSON.stringify({id, size: file.size, name: file.name || 'file'});
}
export const claimFile = () => keepFile(incomingFile);
export const releaseFile = id => draftFiles.delete(id);
export function chooseFile() {
    return new Promise(resolve => {
        const input = document.createElement('input');
        input.type = 'file';
        input.onchange = () => resolve(keepFile(input.files[0]));
        input.oncancel = () => resolve('');
        input.click();
    });
}
export async function readIncomingFile(id, offset) {
    const file = draftFiles.get(id);
    if (!file) return '';
    return new Promise((resolve, reject) => {
        const reader = new FileReader();
        reader.onerror = () => reject(reader.error);
        reader.onload = () => resolve(reader.result.slice(reader.result.indexOf(',') + 1));
        reader.readAsDataURL(file.slice(offset, offset + 524288));
    });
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
export function openLive(path) {
    const frame = document.createElement("iframe");
    frame.src = path;
    frame.allow = "microphone 'self'; camera 'self'; autoplay 'self'; fullscreen 'self'";
    frame.title = "DuChat";
    frame.style.cssText = "position:fixed;inset:0;width:100%;height:100%;border:none;z-index:2147483647;background:#14232e";
    function close(event) {
        if(event.origin !== location.origin || event.source !== frame.contentWindow || event.data !== "duchat-live-close")return;
        frame.remove();
        window.removeEventListener("message",close);
    }
    window.addEventListener("message",close);
    document.body.append(frame);
    frame.focus();
}

let viewer;
export function showViewer(html, receive) {
    hideViewer();
    const frame = document.createElement("iframe");
    const previous = document.activeElement;
    frame.setAttribute("sandbox", "allow-scripts allow-downloads");
    frame.allow = "autoplay; fullscreen";
    frame.title = "DuChat";
    frame.dataset.duchatViewer = "";
    frame.style.cssText = "position:fixed;inset:0;width:100%;height:100%;border:0;background:#07090d;z-index:2147483646";
    const listen = e => {
        if (e.source === frame.contentWindow && e.origin === "null" && typeof e.data === "string") receive(e.data);
    };
    viewer = {frame, listen, previous};
    window.addEventListener("message", listen);
    frame.srcdoc = html;
    document.body.append(frame);
    frame.focus();
}
export function postViewer(json) {
    viewer?.frame.contentWindow.postMessage(JSON.parse(json), "*");
}
export function hideViewer() {
    if (!viewer) return;
    const {frame, listen, previous} = viewer;
    viewer = null;
    window.removeEventListener("message", listen);
    frame.remove();
    if (previous?.isConnected) previous.focus({preventScroll:true});
}
