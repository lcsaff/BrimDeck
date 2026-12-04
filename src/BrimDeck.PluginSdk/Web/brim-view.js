// BrimDeck custom-webview-v1. The host injects this public SDK bridge automatically.
(() => {
  if (!location.hostname.endsWith('.brimview.invalid') || globalThis.brimView) return;
  let state, context;
  const states = new Set(), contexts = new Set(), pending = [], paused = new Set();
  const emit = (listeners, value) => { for (const fn of listeners) { try { fn(value); } catch {} } };
  function send(message, limit = 1000000) {
    if (new TextEncoder().encode(JSON.stringify(message)).length > limit) throw new RangeError('Message too large');
    if (!context) { if (pending.length >= 64) throw new RangeError('View not ready'); pending.push(message); return; }
    chrome.webview.postMessage({ ...message, token: context.documentToken });
  }
  const api = Object.freeze({
    version: 1,
    sendEvent(name, payload = null) {
      if (typeof name !== 'string' || !/^[a-zA-Z][a-zA-Z0-9_.-]{0,127}$/.test(name)) throw new TypeError('Invalid event name');
      send({ type: 'event', name, payload });
    },
    onState(fn) { if (typeof fn !== 'function') throw new TypeError('Listener required'); states.add(fn); if (state !== undefined) queueMicrotask(() => fn(state)); return () => states.delete(fn); },
    onContext(fn) { if (typeof fn !== 'function') throw new TypeError('Listener required'); contexts.add(fn); if (context !== undefined) queueMicrotask(() => fn(context)); return () => contexts.delete(fn); },
    setViewState(payload) { send({ type: 'transient', payload }, 64000); }
  });
  Object.defineProperty(globalThis, 'brimView', { value: api, writable: false, configurable: false });
  chrome.webview.addEventListener('message', ({ data: m }) => {
    if (m?.type === 'state') { state = m.state; emit(states, state); }
    else if (m?.type === 'context') {
      context = m.context;
      for (const [key, value] of Object.entries(context.colors ?? {})) document.documentElement.style.setProperty('--brim-' + key, value);
      document.documentElement.style.setProperty('--brim-font', context.fontFamily);
      document.documentElement.dataset.reducedMotion = String(context.reducedMotion);
      if (!context.visible || context.reducedMotion) {
        for (const animation of document.getAnimations()) if (animation.playState === 'running') { animation.pause(); paused.add(animation); }
      } else { for (const animation of paused) animation.play(); paused.clear(); }
      emit(contexts, context);
      while (pending.length) send(pending.shift());
    }
  });
  addEventListener('DOMContentLoaded', () => chrome.webview.postMessage({ type: 'ready' }), { once: true });
})();
