'use strict';
/* What both views share: the connection to the engine, the state, the basic controls, and the switch between the views.
   Each view brings its own got (what to do with a message), put, slider, render and colours. */
const token = new URLSearchParams(location.search).get('token') || '';
const $ = s => document.querySelector(s);
/** h('div.cls', {attrs}, ...children). Text is always inserted as text, never as HTML. */
function h(tag, a = {}, ...kids) {
  const [t, ...c] = tag.split('.'), e = document.createElement(t); if (c.length) e.className = c.join(' ');
  for (const k in a) { if (k.startsWith('on')) e.addEventListener(k.slice(2), a[k]); else if (k === 'style') e.style.cssText = a[k]; else if (a[k] === true) e.setAttribute(k, ''); else if (a[k] !== false && a[k] != null) e.setAttribute(k, a[k]); }
  e.append(...kids.flat(Infinity).filter(x => x != null && x !== false)); return e;
}
const ICONS = {
  mic: 'M12 3a3 3 0 0 1 3 3v5a3 3 0 0 1-6 0V6a3 3 0 0 1 3-3M5.5 11a6.5 6.5 0 0 0 13 0M12 17.5V21', screen: 'M3 5h18v11H3zM8.5 20h7M12 16v4', game: 'M7 8h10a5 5 0 0 1 5 5v1.5a3 3 0 0 1-5.5 1.5h-9A3 3 0 0 1 2 14.5V13a5 5 0 0 1 5-5M7 11v3M5.5 12.5h3M15.5 12h.01M18 13.5h.01',
  music: 'M9 18V6l11-2v12M9 18a2.8 2.8 0 1 1-5.6 0A2.8 2.8 0 0 1 9 18M20 16a2.8 2.8 0 1 1-5.6 0 2.8 2.8 0 0 1 5.6 0', chat: 'M4 5h16v11h-9l-5 4v-4H4z', pads: 'M4 4h6v6H4zM14 4h6v6h-6zM4 14h6v6H4zM14 14h6v6h-6z', web: 'M12 3a9 9 0 1 0 0 18 9 9 0 0 0 0-18M3 12h18M12 3c3.6 3.5 3.6 14.500 0 18M12 3c-3.600 3.500-3.600 14.500 0 18',
  plug: 'M5 3v4M10 3v4M3 7h9v2.500a4.500 4.500 0 0 1-9 0zM7.500 14v2.500a4 4 0 0 0 8 0V10a3 3 0 0 1 6 0v11', head: 'M4 15v-3a8 8 0 0 1 16 0v3M4 14h3v6H5a1 1 0 0 1-1-1zM20 14h-3v6h2a1 1 0 0 0 1-1z', speaker: 'M4 9h4l5-4v14l-5-4H4zM16.500 9a4 4 0 0 1 0 6M19 6.500a8 8 0 0 1 0 11',
  cast: 'M12 12h.01M8.500 15.500a5 5 0 0 1 0-7M15.500 8.500a5 5 0 0 1 0 7M5.600 18.400a9 9 0 0 1 0-12.800M18.400 5.600a9 9 0 0 1 0 12.800', plus: 'M12 5v14M5 12h14', close: 'M6 6l12 12M18 6L6 18', down: 'M6 9l6 6 6-6', play: 'M7 4.500v15l12-7.500z', pause: 'M8 5v14M16 5v14', next: 'M5 5v14l10-7zM19 5v14', prev: 'M19 5v14L9 12zM5 5v14',
  loop: 'M17 3l3.500 3.500L17 10M3.500 11V9.500a3 3 0 0 1 3-3h14M7 21l-3.500-3.500L7 14M20.500 13v1.500a3 3 0 0 1-3 3h-14', bin: 'M4.500 7h15M9.500 7V4h5v3M6.500 7l1 13h9l1-13M10 11v5M14 11v5', up: 'M6 15l6-6 6 6', undo: 'M8 5L4 9l4 4M4 9h10a5.500 5.500 0 0 1 0 11h-3', warn: 'M12 4l9 16H3zM12 10v4M12 17h.01', check: 'M5 12.500l4.500 4.500L19 7', scene: 'M12 3l9 5-9 5-9-5zM3 13l9 5 9-5', left: 'M15 6l-6 6 6 6', right: 'M9 6l6 6-6 6', wave: 'M3 12h2l2-6 4 12 4-14 3 8h3', min: 'M5 18h14', max: 'M5 5h14v14H5z', restore: 'M9 9V5h10v10h-4M5 9h10v10H5z', knob: 'M12 4.5a7.5 7.5 0 1 0 0 15 7.5 7.5 0 0 0 0-15M12 4.5V11', grip: 'M7 9h.01M12 9h.01M17 9h.01M7 15h.01M12 15h.01M17 15h.01', mark: 'M3 5c7 0 6 7 11 7M3 19c7 0 6-7 11-7M3 12h18'
};
const CHANNEL_ICONS = ['mic', 'screen', 'game', 'music', 'chat', 'pads', 'web', 'plug'];
function icon(name) { const n = 'http://www.w3.org/2000/svg', s = document.createElementNS(n, 'svg'), p = document.createElementNS(n, 'path'); s.setAttribute('viewBox', '0 0 24 24'); s.setAttribute('aria-hidden', 'true'); s.setAttribute('class', 'i'); p.setAttribute('d', ICONS[name]); s.append(p); return s; }

let S, scenes = [], ownPresets = {}, tags = [], recFolder = '', devices = [], apps = [], learnCb = null, appsCb = null, status = { strips: [], buses: [], midi: [], virtual: { phase: 'off', message: '', ports: [] } }, M = null, ws, scene = '', mixId = null;
/** Several patches often arrive together, such as a new source. They need one redraw. */
function redraw() { cancelAnimationFrame(redraw.f); redraw.f = requestAnimationFrame(render); }
function theme() { const d = !!S.settings.dark; document.documentElement.classList.toggle('light', !d); try { localStorage.dark = d ? 1 : ''; } catch { } colours(); }
const watchers = new Map(), inApp = !!window.chrome?.webview;
const clamp = (v, a, b) => Math.min(b, Math.max(a, v));
const send = o => ws?.readyState === 1 && ws.send(JSON.stringify(o));
/** An input that carries a voice. Empty ones count too while they still look like a microphone. */
const isMic = s => s.source.kind === 'device' || s.source.kind === 'dualSense' || s.source.kind === 'none' && !s.color;
const get = p => p.split('.').reduce((o, k) => o?.[k], S);
function set(p, v) { put(p, v); send({ c: 'set', path: p, value: v }); }
function fire(p) { watchers.get(p)?.forEach(f => f()); }
function watch(p, f) { if (!watchers.has(p)) watchers.set(p, new Set()); watchers.get(p).add(f); f(); }
/** Drops watchers that belong to a part of the page that is about to be rebuilt. on.end(f) also runs f then, for a part inside that part. */
function scope(run) { const added = [], ends = [], on = (p, f) => { watch(p, f); added.push([p, f]); }; on.end = f => ends.push(f); run(on); return () => { ends.forEach(f => f()); added.forEach(([p, f]) => watchers.get(p)?.delete(f)); }; }
/** Rebuilds a part of the page and gives the focus back to the control with the same label. */
function keepFocus(box, build) { const now = document.activeElement, label = box.contains(now) && now.getAttribute('aria-label'); build(); if (label && !box.contains(document.activeElement)) [...box.querySelectorAll('[aria-label]')].find(e => e.getAttribute('aria-label') === label)?.focus({ preventScroll: true }); }
/** act: [label, function] adds a button, such as Undo. */
function toast(t, err, act) { const e = $('#toast'); e.replaceChildren(err ? icon('warn') : icon('check'), h('span', {}, t), act ? h('button', { onclick: () => { e.className = ''; act[1](); } }, act[0]) : ''); e.className = 'show' + (err ? ' error' : ''); clearTimeout(toast.t); toast.t = setTimeout(() => e.className = '', act ? 9000 : err ? 6500 : 3500); }

function connect() {
  ws = new WebSocket(`ws://${location.host}/ws?token=${encodeURIComponent(token)}`);
  ws.onopen = () => $('#offline').hidden = true;
  ws.onclose = () => { mixId = null; $('#offline').hidden = false; setTimeout(connect, 1000); };
  ws.onmessage = e => {
    const m = JSON.parse(e.data), v = m.t === 'state' ? m.state.settings.view : m.path === 'settings.view' ? m.value : VIEW;
    if (v !== VIEW && VIEWS[v]) return location.reload();
    if (m.t === 'm') M = m;
    else if (m.t === 'apps') { apps = m.apps; fire('apps'); appsCb?.(apps); }
    else if (m.t === 'learn') learnCb?.(m.trigger);
    else if (m.t === 'error' || m.t === 'info') { toast(m.text, m.t === 'error'); if (m.t === 'error') send({ c: 'state' }); }
    else got[m.t]?.(m);
  };
}

/* ---------- the two views ---------- */
const VIEW = document.documentElement.dataset.view, VIEWS = { scene: ['Scene', 'A strip for every sound and mix, with all its controls in reach'], stream: ['Stream', 'Sounds on the left, who hears them on the right'] };
/** The server decides which view it serves and answers in order, so once the state comes back the page can load again. */
function swap(v) { if (v === VIEW) return; send({ c: 'set', path: 'settings.view', value: v }); send({ c: 'state' }); }
$('#view').replaceChildren(...Object.entries(VIEWS).map(([k, [t, hint]]) => h('button', { 'aria-pressed': String(k === VIEW), 'aria-label': t + ' view', title: `${hint} (V)`, onclick: () => swap(k) }, t, h('span', {}, 'view'))));
/** How large everything is. The window does the scaling, so in a browser its own zoom applies. */
const zoom = v => set('settings.zoom', clamp(Math.round(v * 20) / 20, .7, 1.4));
const sizeBox = () => { const p = 'settings.zoom', out = h('span.num'); pw(p, () => out.textContent = pct(get(p))); return h('div.line', {}, h('span', {}, 'Size'), h('div.size', { role: 'group', 'aria-label': 'Size' }, h('button', { 'aria-label': 'Smaller', onclick: () => zoom(get(p) - .05) }, '−'), out, h('button', { 'aria-label': 'Larger', onclick: () => zoom(get(p) + .05) }, '+'))); };
addEventListener('keydown', e => {
  if (!S || $('#dlg').open) return;
  if (e.ctrlKey && inApp && ['+', '=', '-', '0'].includes(e.key)) { e.preventDefault(); zoom(e.key === '0' ? 1 : S.settings.zoom + (e.key === '-' ? -.05 : .05)); }
  else if (e.key.toLowerCase() === 'v' && !e.ctrlKey && !e.altKey && !e.metaKey && !e.repeat && !e.target.closest?.('input,select,[popover]')) { e.preventDefault(); swap(VIEW === 'scene' ? 'stream' : 'scene'); }
});
if (inApp) addEventListener('wheel', e => { if (!e.ctrlKey) return; e.preventDefault(); if (S) zoom(S.settings.zoom - Math.sign(e.deltaY) * .05); }, { passive: false });

/* ---------- parameters ---------- */
const db = v => (v > 0 ? '+' : v < 0 ? '−' : '') + Math.abs(v).toFixed(1) + ' dB', ms = v => v < 10 ? v.toFixed(1) + ' ms' : Math.round(v) + ' ms', hz = v => v >= 1000 ? (v / 1000).toFixed(v >= 1e4 ? 1 : 2) + ' kHz' : Math.round(v) + ' Hz', pct = v => Math.round(v * 100) + '%';
const lin = (min, max, def, fmt, step) => ({ min, max, def, fmt, step, zero: min < 0 && max > 0 ? -min / (max - min) : 0, to: v => (v - min) / (max - min), from: x => min + x * (max - min) });
const log = (min, max, def, fmt) => ({ min, max, def, fmt, zero: 0, log: true, to: v => Math.log(v / min) / Math.log(max / min), from: x => min * (max / min) ** x });
const fade = { min: -60, max: 12, def: 0, zero: 0, fmt: v => v <= -60 ? '−∞' : db(v), step: .5, snap: .35, to: v => ((clamp(v, -60, 12) + 60) / 72) ** 1.5, from: x => x ** (1 / 1.5) * 72 - 60 };
/** What the state brings along besides the mix. When the whole mix was replaced, earlier steps can't be taken back any more. */
function took(m) { scenes = m.scenes; scene = m.scene; ownPresets = m.presets; tags = m.tags; recFolder = m.recordFolder; if (m.mix !== mixId) { mixId = m.mix; forget(); } }
const panFmt = v => Math.abs(v) < .01 ? 'Centre' : pct(Math.abs(v)) + (v < 0 ? ' L' : ' R');
/** Front to rear. pc: typed and shown as a percentage. */
const depthSpec = { ...lin(-1, 1, 0, v => Math.abs(v) < .01 ? 'Middle' : pct(Math.abs(v)) + (v < 0 ? ' front' : ' rear')), pc: true };
const fileName = f => f.split(/[\\/]/).pop().replace(/\.[^.]+$/, '');
/* A control works on a setting path, or on { get, set, deps } when one knob stands for several settings. */
const read = x => typeof x === 'string' ? get(x) : x.get(), write = (x, v) => typeof x === 'string' ? set(x, v) : x.set(v), follow = (x, f, on) => (typeof x === 'string' ? [x] : x.deps).forEach(d => on(d, f));
/** Turns an element into a box to type a value in. done() puts the normal text back. */
function typeValue(el, x, spec, done) {
  if (el.querySelector('input')) return; const pc = spec.pc || spec.fmt === pct || spec.fmt === panFmt, i = h('input', { value: +(read(x) * (pc ? 100 : 1)).toFixed(2), 'aria-label': 'Value' }); let over = false;
  const end = ok => { if (over) return; over = true; const v = parseFloat(i.value.replace(',', '.').replace('−', '-')); i.remove(); if (ok && isFinite(v)) write(x, clamp(pc ? v / 100 : v, spec.min, spec.max)); done(); };
  i.onkeydown = e => { e.stopPropagation(); if (e.key === 'Enter') end(true); if (e.key === 'Escape') end(false); }; i.onpointerdown = e => e.stopPropagation(); i.ondblclick = e => e.stopPropagation(); i.onblur = () => end(true); el.replaceChildren(i); i.focus(); i.select();
}
function editable(el, x, spec, show) { el.title = 'Click to type a value'; el.onclick = () => typeValue(el, x, spec, show); }
function bar(path, spec, label, on = watch) {
  const fill = h('i'), knob = h('b'), track = h('div.track' + (spec.zero ? '.mid' : ''), {}, fill, knob); slider(track, path, spec, { label });
  on(path, () => { const v = get(path); if (v == null) return; const x = clamp(spec.to(v), 0, 1); fill.style.left = Math.min(x, spec.zero) * 100 + '%'; fill.style.width = Math.abs(x - spec.zero) * 100 + '%'; knob.style.left = x * 100 + '%'; track.setAttribute('aria-valuenow', +v.toFixed(3)); track.setAttribute('aria-valuetext', spec.fmt(v)); });
  return track;
}
function num(path, spec, on = watch) { const n = h('div.num'), show = () => { const v = get(path); if (v != null) n.textContent = spec.fmt(v); }; editable(n, path, spec, show); on(path, show); return n; }
const param = (label, path, spec) => h('div.p', {}, h('label', {}, label), bar(path, spec, label, pw), num(path, spec, pw));
function toggle(cls, text, path, title, on = watch) { const b = h('button' + cls, { title, 'aria-label': title, onclick: () => { write(path, !read(path)); show(); } }, text), show = () => { b.classList.toggle('on', !!read(path)); b.setAttribute('aria-pressed', !!read(path)); }; follow(path, show, on); show(); return b; }
const sw = (path, title) => toggle('.sw', '', path, title, pw);
const check = (label, path, hint) => h('div.check', {}, sw(path, label), h('div', {}, label, hint && h('p.dim', {}, hint)));
/** Options are [value, text] pairs, or [groupName, [pairs]] for a group. */
function select(opts, value, on, label) {
  const o = ([v, t]) => h('option', { value: v, selected: v === value }, t), s = h('select', { 'aria-label': label, onchange: () => on(s.value) }, opts.map(x => Array.isArray(x[1]) ? h('optgroup', { label: x[0] }, x[1].map(o)) : o(x))); return s;
}
function confirmButton(text, act, cls = '') { let t; const b = h('button' + cls, { onclick: () => { if (b.dataset.sure) { clearTimeout(t); delete b.dataset.sure; b.textContent = text; act(); return; } b.dataset.sure = 1; b.textContent = 'Click again to confirm'; t = setTimeout(() => { delete b.dataset.sure; b.textContent = text; }, 3000); } }, text); return b; }
/** "Speakers (Realtek(R) Audio)" becomes the model, which people recognise, and the kind. */
function deviceName(n) { const m = /^(.*?) \((.*)\)$/.exec(n || ''); return m ? { model: m[2], kind: m[1] } : { model: n || '', kind: '' }; }
