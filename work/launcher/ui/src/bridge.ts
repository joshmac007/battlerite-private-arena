declare global {
  interface Window {
    chrome?: {
      webview?: {
        postMessage: (message: string) => void;
        addEventListener: (type: 'message', listener: (ev: { data: string }) => void) => void;
      };
    };
  }
}

type PendingCall = {
  resolve: (value: any) => void;
  reject: (err: Error) => void;
};

type EventHandler = (payload: any) => void;

const pending = new Map<string, PendingCall>();
const listeners = new Map<string, Set<EventHandler>>();
let seq = 1;
let initialized = false;

function ensureInit() {
  if (initialized) return;
  initialized = true;
  if (window.chrome?.webview) {
    window.chrome.webview.addEventListener('message', (ev) => {
      try {
        const msg = typeof ev.data === 'string' ? JSON.parse(ev.data) : ev.data;
        if (msg.type === 'rpcResponse' && msg.id) {
          const p = pending.get(msg.id);
          if (!p) return;
          pending.delete(msg.id);
          if (msg.ok) p.resolve(msg.result);
          else p.reject(new Error(msg.error || 'Request failed'));
        } else if (msg.type === 'event' && msg.event) {
          const set = listeners.get(msg.event);
          if (set) set.forEach((fn) => fn(msg.payload));
        }
      } catch (err) {
        console.error('Bridge parse error:', err);
      }
    });
  }
}

export function isWebViewHost(): boolean {
  return Boolean(window.chrome?.webview);
}

export function rpc<T = any>(method: string, params: Record<string, any> = {}): Promise<T> {
  ensureInit();
  if (!window.chrome?.webview) {
    return Promise.reject(new Error('Launcher backend is only available inside BattleriteArenaLauncher.exe'));
  }
  const id = `r_${Date.now()}_${seq++}`;
  return new Promise<T>((resolve, reject) => {
    pending.set(id, { resolve, reject });
    window.chrome!.webview!.postMessage(JSON.stringify({ id, method, params }));
  });
}

export function onBridgeEvent(event: string, handler: EventHandler): () => void {
  ensureInit();
  let set = listeners.get(event);
  if (!set) {
    set = new Set();
    listeners.set(event, set);
  }
  set.add(handler);
  return () => {
    set?.delete(handler);
  };
}

export function playChime(kind: 'ready' | 'launch' | 'join' = 'ready') {
  try {
    const AudioCtx = window.AudioContext || (window as any).webkitAudioContext;
    if (!AudioCtx) return;
    const ctx = new AudioCtx();
    const notes = kind === 'launch' ? [523.25, 659.25, 783.99] : kind === 'join' ? [440, 554.37] : [587.33, 880];
    notes.forEach((freq, i) => {
      const osc = ctx.createOscillator();
      const gain = ctx.createGain();
      osc.type = 'triangle';
      osc.frequency.value = freq;
      gain.gain.setValueAtTime(0.001, ctx.currentTime + i * 0.08);
      gain.gain.exponentialRampToValueAtTime(0.08, ctx.currentTime + i * 0.08 + 0.02);
      gain.gain.exponentialRampToValueAtTime(0.0001, ctx.currentTime + i * 0.08 + 0.28);
      osc.connect(gain);
      gain.connect(ctx.destination);
      osc.start(ctx.currentTime + i * 0.08);
      osc.stop(ctx.currentTime + i * 0.08 + 0.3);
    });
  } catch {
    // ignore audio errors
  }
}
