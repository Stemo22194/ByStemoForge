// Runs inside the previewed page only: it is never written into the project.
(() => {
  if (window.top !== window || !window.chrome?.webview) return;
  const query = new URLSearchParams(location.search);
  const solo = query.get('solo'), edit = query.has('modifica'), scrolls = edit || query.has('scorri');
  const post = (message) => window.chrome.webview.postMessage(message);
  const modules = new Map();
  let anchor = null, selected = null, press = null, dragging = null, layer = null;

  const style = document.createElement('style');
  style.textContent = edit
    ? '[data-forge-esempio]{opacity:.6}[data-forge-campo]{cursor:text}[data-forge-campo]:hover{background:rgb(71 120 232/.28)}*{user-select:none!important}'
    : scrolls ? '' : '::-webkit-scrollbar{display:none}';
  const root = () => document.head ?? document.documentElement;

  const rect = (id) => modules.get(id).getBoundingClientRect();
  const ids = () => [...modules.keys()];
  const at = (y) => { const i = ids().findIndex((id) => { const r = rect(id); return y < r.top + r.height / 2; }); return i < 0 ? modules.size : i; };
  const edge = (i) => {
    const all = ids();
    if (i < all.length) return rect(all[i]).top;
    if (all.length) return rect(all.at(-1)).bottom;
    const before = anchor?.previousElementSibling, after = anchor?.nextElementSibling;
    return before ? before.getBoundingClientRect().bottom : after ? after.getBoundingClientRect().top
      : (anchor?.parentElement ?? document.body).getBoundingClientRect().top;
  };

  const tools = () => {
    const host = document.createElement('forge-strumenti');
    host.style.cssText = 'position:fixed;inset:0;pointer-events:none;z-index:2147483647';
    const shadow = host.attachShadow({ mode: 'closed' });
    shadow.innerHTML = `<style>
      .linea{position:absolute;left:0;right:0;height:4px;margin-top:-2px;background:#2c5ac4;box-shadow:0 0 0 1px #fff}
      .linea b{position:absolute;left:16px;top:-14px;padding:4px 12px;border-radius:5px;background:#2c5ac4;color:#fff;font:600 16px/1.4 "Segoe UI",sans-serif;box-shadow:0 0 0 1px #fff}
      .scelto{position:absolute;left:0;right:0;box-shadow:inset 0 0 0 3px #4778e8}
      [hidden]{display:none}</style><div class="scelto" hidden></div><div class="linea" hidden><b></b></div>`;
    document.documentElement.append(host);
    return { frame: shadow.querySelector('.scelto'), line: shadow.querySelector('.linea'), name: shadow.querySelector('b') };
  };
  const frame = () => {
    if (!layer) return;
    layer.frame.hidden = !modules.has(selected);
    if (layer.frame.hidden) return;
    const r = rect(selected);
    layer.frame.style.top = r.top + 'px';
    layer.frame.style.height = r.height + 'px';
  };
  const line = (y, name) => {
    if (y < 60) scrollBy(0, -18); else if (y > innerHeight - 60) scrollBy(0, 18);
    layer.name.textContent = name;
    layer.line.hidden = false;
    layer.line.style.top = Math.min(innerHeight - 20, Math.max(20, edge(at(y)))) + 'px';
  };
  const clear = () => { press = dragging = null; if (layer) layer.line.hidden = true; document.documentElement.style.cursor = ''; };
  const owner = (target) => ids().find((id) => modules.get(id).intersectsNode(target));

  document.addEventListener('DOMContentLoaded', () => {
    root().append(style);
    const walker = document.createTreeWalker(document, NodeFilter.SHOW_COMMENT), starts = {};
    for (let node; (node = walker.nextNode());) {
      const text = node.data.trim();
      if (text.startsWith('forge-inizio:')) starts[text.slice(13)] = node;
      else if (text.startsWith('forge-fine:') && starts[text.slice(11)]) {
        const range = document.createRange();
        range.setStartAfter(starts[text.slice(11)]);
        range.setEndBefore(node);
        modules.set(text.slice(11), range);
      } else if (text === 'forge:sezioni') anchor = node;
    }
    if (solo && modules.has(solo)) { const main = document.createElement('main'); main.append(modules.get(solo).cloneContents()); document.body.replaceChildren(main); modules.clear(); }
    if (edit) {
      layer = tools();
      new ResizeObserver(frame).observe(document.body);
      addEventListener('load', frame);
    }
    if (scrolls) {
      const y = sessionStorage.getItem('forge-y');
      if (y) scrollTo({ top: +y, behavior: 'instant' });
      addEventListener('scroll', () => { sessionStorage.setItem('forge-y', scrollY); frame(); }, { passive: true });
    }
    post({ tipo: 'pronta' });
  });

  const stop = (event) => { event.preventDefault(); event.stopImmediatePropagation(); };
  // The page is only looked at: links, forms and its own buttons stay still.
  for (const name of ['mousedown', 'mouseup', 'dblclick', 'auxclick', 'submit', 'dragstart', 'contextmenu', 'touchstart'])
    addEventListener(name, stop, { capture: true, passive: false });
  addEventListener('click', stop, true);
  addEventListener('keydown', (event) => { if (event.key === 'Escape' && dragging) { clear(); post({ tipo: 'fine' }); } stop(event); }, true);

  if (!edit) return;
  addEventListener('pointerdown', (event) => {
    event.stopImmediatePropagation();
    if (event.button || !(event.target instanceof Element)) return;
    press = { x: event.clientX, y: event.clientY, target: event.target, id: owner(event.target) };
    if (press.id) event.target.setPointerCapture?.(event.pointerId);
  }, true);
  addEventListener('pointermove', (event) => {
    event.stopImmediatePropagation();
    if (!press?.id) return;
    if (!dragging && Math.hypot(event.clientX - press.x, event.clientY - press.y) > 6) {
      dragging = press.id;
      document.documentElement.style.cursor = 'grabbing';
      post({ tipo: 'inizio', id: dragging });
    }
    if (dragging) line(event.clientY, window.__forgeNomi?.[dragging] ?? dragging);
  }, true);
  addEventListener('pointerup', (event) => {
    event.stopImmediatePropagation();
    const from = press, moved = dragging, inside = event.clientX >= 0 && event.clientX <= innerWidth && event.clientY >= 0 && event.clientY <= innerHeight;
    clear();
    if (moved) { post({ tipo: 'fine' }); if (inside) post({ tipo: 'sposta', id: moved, posizione: at(event.clientY) }); return; }
    if (!from) return;
    const field = from.target.closest('[data-forge-campo]');
    if (from.id) { selected = from.id; frame(); post({ tipo: 'scegli', id: from.id }); }
    if (field) post({ tipo: 'campo', chiave: field.dataset.forgeCampo });
  }, true);
  addEventListener('pointercancel', () => { if (dragging) post({ tipo: 'fine' }); clear(); }, true);

  window.chrome.webview.addEventListener('message', ({ data }) => {
    if (!layer) return;
    if (data.tipo === 'nomi') window.__forgeNomi = data.nomi;
    else if (data.tipo === 'scegli') {
      selected = data.id;
      frame();
      if (data.mostra && modules.has(selected)) { const r = rect(selected); if (r.top < 0 || r.top > innerHeight - 120) scrollBy({ top: r.top - innerHeight / 4, behavior: 'smooth' }); }
    } else if (data.tipo === 'sopra') line(data.y, data.nome);
    else if (data.tipo === 'via') clear();
    else if (data.tipo === 'lascia') { const i = at(data.y); clear(); post({ tipo: 'sposta', id: data.id, posizione: i }); }
  });
})();
