'use strict';
/* Scene view: what is selected, what happens when the engine reports something, and the controls of the strips. */
let sel = { kind: 'strips', i: 0 }, tab = 'channel', opened = false, view = -1;
const stage = { strips: 'eq', buses: 'eq' }, PAD = 15;
function put(p, v) { const k = p.split('.'), l = k.pop(), o = k.reduce((o, x) => o?.[x], S); if (o) { o[l] = v; fire(p); if (p === 'settings.dark') theme(); if (p.startsWith('settings.layout')) layout(); if (/^(strips|buses)\.\d+\.name$/.test(p)) renderTabs(); } }
/** What to do with each kind of message from the engine. The rest is in base.js. */
const got = {
  state(m) { const at = sel.kind === 'strips' && S?.strips[sel.i]?.id; S = m.state; if (at) { const k = S.strips.findIndex(s => s.id === at); if (k >= 0) sel.i = k; } if (justAdded) sel = { kind: 'strips', i: S.strips.length - 1 }; took(m); if (view >= S.buses.length) view = -1; theme(); layout(); glide(); render(); if (justAdded) { justAdded = false; sourceDialog(S.strips.length - 1); } if (!S.settings.setupDone && devices.length) setup(); },
  patch(m) { put(m.path, m.value); if (/^settings\.(record|midi|volume|start)/.test(m.path) && tab === 'settings' || /^player\./.test(m.path) && tab === 'sounds') renderPanel(); if (/^settings\.listen/.test(m.path)) listening(); if (/^strips\.\d+\.source\.kind$|\.folded$/.test(m.path)) redraw(); if (/^buses\.\d+\.device$/.test(m.path)) { renderBuses(); if (tab === 'channel' && sel.kind === 'buses' && !busy()) renderPanel(); } },
  devices(m) { devices = m.devices; fire('apps'); if (S && !S.settings.setupDone) setup(); else if (S && !busy()) renderPanel(); },
  status(m) { const was = JSON.stringify(status.virtual), slim = S && S.buses.map((_, i) => idle(i)).join(); status = m; fire('status'); showUpdate(); if (S && was !== JSON.stringify(m.virtual) && tab === 'settings' && !busy()) renderPanel(); if (was !== JSON.stringify(m.virtual) && $('#dlg').open && $('#dlg').dataset.setup) setup(true); if (S && slim !== S.buses.map((_, i) => idle(i)).join()) renderBuses(); }
};
/** True while the user is typing or choosing in the detail panel, so a refresh would interrupt them. */
const busy = () => $('#panel').contains(document.activeElement) && document.activeElement.matches('input,select');

/** Shared control behaviour: drag, wheel, arrows, double-click to reset, Shift for fine moves. type() runs on a click without a drag. */
function slider(el, x, spec, { vertical, label, travel, type, wheel }) {
  el.tabIndex = 0; el.setAttribute('role', 'slider'); el.setAttribute('aria-label', label); el.setAttribute('aria-valuemin', spec.min); el.setAttribute('aria-valuemax', spec.max); if (vertical) el.setAttribute('aria-orientation', 'vertical');
  const nudge = d => write(x, +clamp(spec.log ? read(x) * 1.05 ** d : read(x) + d * (spec.step || (spec.max - spec.min) / 100), spec.min, spec.max).toFixed(4));
  el.onpointerdown = e => {
    if (e.button) return; el.setPointerCapture(e.pointerId); el.focus({ preventScroll: true }); el.classList.add('held'); clearTimeout(el.once); let pos = spec.to(read(x)), last = vertical ? e.clientY : e.clientX, far = 0;
    const r = el.getBoundingClientRect(), size = travel || Math.max(40, vertical ? r.height - PAD * 2 : r.width);
    if (!vertical && !e.shiftKey) { pos = clamp((e.clientX - r.left) / size, 0, 1); write(x, spec.from(pos)); }
    el.onpointermove = m => { const now = vertical ? m.clientY : m.clientX, d = (vertical ? last - now : now - last); last = now; if (!d) return; far += Math.abs(d); if (vertical && far < 3) return; pos = clamp(pos + d / size * (m.shiftKey ? .15 : 1), 0, 1); let v = spec.from(pos); if (spec.snap && Math.abs(v - spec.def) < spec.snap) v = spec.def; write(x, v); };
    el.onpointerup = el.onpointercancel = u => { el.onpointermove = null; el.classList.remove('held'); if (type && u.type === 'pointerup' && far < 3) el.once = setTimeout(() => type(e), 230); el.onpointerup = el.onpointercancel = null; };
  };
  el.ondblclick = () => { clearTimeout(el.once); write(x, spec.def); }; el.addEventListener('wheel', e => { if (e.ctrlKey || wheel && !wheel()) return; e.preventDefault(); nudge(e.deltaY < 0 ? 1 : -1); }, { passive: false });
  el.addEventListener('keydown', e => { if (e.target !== el) return; const d = { ArrowUp: 1, ArrowRight: 1, ArrowDown: -1, ArrowLeft: -1, PageUp: 6, PageDown: -6 }[e.key]; if (d) { e.preventDefault(); e.stopPropagation(); nudge(d); } if (e.key === 'Home') { e.preventDefault(); write(x, spec.def); } if (e.key === 'Enter' && type) { e.preventDefault(); type(); } });
}
function svg(tag, a, ...kids) { const e = document.createElementNS('http://www.w3.org/2000/svg', tag); for (const k in a) e.setAttribute(k, a[k]); e.append(...kids); return e; }
/** A dial with its value in the middle. more() opens the full controls behind it. */
function knob(name, x, spec, label, on = watch, more) {
  const val = svg('path', { d: DIAL, pathLength: 100, class: 'v' }), dot = svg('circle', { cx: 20, cy: 5, r: 2.6, class: 'dot' }), num = h('span.kn'), dial = h('div.dial', {}, svg('svg', { viewBox: '0 0 40 40', 'aria-hidden': 'true' }, svg('path', { d: DIAL, class: 't' }), val, dot), num);
  const show = () => { const v = read(x); if (v == null) return; const p = clamp(spec.to(v), 0, 1), s = Math.min(p, spec.zero) * 100, l = Math.abs(p - spec.zero) * 100; val.setAttribute('stroke-dasharray', `0 ${s} ${l} 200`); val.style.opacity = l < .5 ? 0 : 1; dot.setAttribute('transform', `rotate(${-135 + 270 * p} 20 20)`); if (!num.querySelector('input')) num.textContent = spec.fmt(v); dial.classList.toggle('rest', Math.abs(v - spec.def) < 1e-3); dial.setAttribute('aria-valuenow', +v.toFixed(2)); dial.setAttribute('aria-valuetext', spec.fmt(v)); };
  slider(dial, x, spec, { vertical: true, label, travel: 150, type: () => typeValue(num, x, spec, show) }); dial.title = `${label}. Drag up or down, click to type, double-click to reset`; follow(x, show, on);
  return h('div.knob', {}, dial, more ? h('button.kt', { title: `More ${name} settings`, onclick: more }, name) : h('span.kt', {}, name));
}
const DIAL = 'M9.39 30.61A15 15 0 1 1 30.61 30.61';
/** A square pad that moves two settings at once. edges: [top, left, right, bottom]. x and y run from -1 to 1, y upwards. */
function pad2(label, edges, x, describe, on = watch) {
  const dot = h('b'), el = h('div.xy', { tabindex: 0, role: 'slider', 'aria-label': label, 'aria-valuemin': -1, 'aria-valuemax': 1, title: `${label}. Drag the dot, double-click to centre it` }, edges.map((t, i) => h('span', { class: 'tlrb'[i] }, t)), dot);
  const show = () => { const [a, b] = x.get(); dot.style.left = 50 + a * 50 + '%'; dot.style.top = 50 - b * 50 + '%'; el.classList.toggle('rest', x.rest ? x.rest() : !a && !b); el.setAttribute('aria-valuenow', +a.toFixed(2)); el.setAttribute('aria-valuetext', describe(a, b)); };
  const go = (a, b) => x.set(Math.abs(a) < .06 ? 0 : +clamp(a, -1, 1).toFixed(3), Math.abs(b) < .06 ? 0 : +clamp(b, -1, 1).toFixed(3));
  el.onpointerdown = e => { if (e.button) return; el.setPointerCapture(e.pointerId); const move = m => { const r = el.getBoundingClientRect(), q = 11; go(((m.clientX - r.left - q) / (r.width - q * 2)) * 2 - 1, 1 - ((m.clientY - r.top - q) / (r.height - q * 2)) * 2); }; move(e); el.onpointermove = move; el.onpointerup = el.onpointercancel = () => el.onpointermove = null; };
  el.ondblclick = () => x.set(0, 0); el.onkeydown = e => { const d = { ArrowLeft: [-1, 0], ArrowRight: [1, 0], ArrowUp: [0, 1], ArrowDown: [0, -1] }[e.key]; if (d) { e.preventDefault(); e.stopPropagation(); const [a, b] = x.get(), n = (v, s) => +clamp(v + s * .1, -1, 1).toFixed(3); x.set(n(a, d[0]), n(b, d[1])); } if (e.key === 'Home') { e.preventDefault(); x.set(0, 0); } };
  x.deps.forEach(d => on(d, show)); return el;
}
const mixName = i => `${tags[i]} ${S.buses[i].name}`;
