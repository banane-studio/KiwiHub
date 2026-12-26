type Pending = { resolve: (v: any) => void; reject: (e: Error) => void };

declare global {
  interface Window {
    chrome?: {
      webview?: {
        postMessage: (s: string) => void;
        addEventListener: (t: "message", cb: (e: { data: any }) => void) => void;
      };
    };
  }
}

const pending = new Map<string, Pending>();
const listeners = new Map<string, Set<(data: any) => void>>();
let seq = 0;

export function hasHost(): boolean {
  return !!window.chrome?.webview;
}

export function initBridge(): void {
  window.chrome?.webview?.addEventListener("message", (e) => {
    let msg: any = e.data;
    if (typeof msg === "string") {
      try {
        msg = JSON.parse(msg);
      } catch {
        return;
      }
    }
    if (!msg) return;
    if (msg.id && pending.has(msg.id)) {
      const p = pending.get(msg.id)!;
      pending.delete(msg.id);
      if (msg.ok) p.resolve(msg.data);
      else p.reject(new Error(msg.error || "Erreur inconnue"));
      return;
    }
    if (msg.event) {
      listeners.get(msg.event)?.forEach((cb) => {
        try {
          cb(msg.data);
        } catch (err) {
          console.error(err);
        }
      });
    }
  });
}

export function call<T = any>(cmd: string, args?: any): Promise<T> {
  return new Promise<T>((resolve, reject) => {
    if (!window.chrome?.webview) {
      reject(new Error("Hôte KiwiHub indisponible"));
      return;
    }
    const id = String(++seq);
    pending.set(id, { resolve, reject });
    window.chrome.webview.postMessage(JSON.stringify({ id, cmd, args: args ?? {} }));
  });
}

export function on(event: string, cb: (data: any) => void): () => void {
  if (!listeners.has(event)) listeners.set(event, new Set());
  listeners.get(event)!.add(cb);
  return () => {
    listeners.get(event)!.delete(cb);
  };
}
