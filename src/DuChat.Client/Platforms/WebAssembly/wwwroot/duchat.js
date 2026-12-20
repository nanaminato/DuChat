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
