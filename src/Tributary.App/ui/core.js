'use strict';
/* Stream view: what is open, and what happens when the engine reports something. */
/** What the card or the full page is about, and which of them is open. */
let sel = { kind: 'strips', i: 0 }, card = false, page = '';
const stage = { strips: 'eq', buses: 'eq' };
function put(p, v) { const k = p.split('.'), l = k.pop(), o = k.reduce((o, x) => o?.[x], S); if (o) { o[l] = v; fire(p); if (p === 'settings.dark') theme(); if (/^strips\.\d+\.sends\.|^buses\.\d+\.device$/.test(p)) regroup(); wake(); } }
/** What to do with each kind of message from the engine. The rest is in base.js. */
const got = {
  state(m) {
    const id = sel.kind === 'strips' && S?.strips[sel.i]?.id; S = m.state; if (id) { const k = S.strips.findIndex(s => s.id === id); if (k >= 0) sel.i = k; else { sel.i = 0; card = false; if (page === 'channel') page = ''; } }
    scenes = m.scenes; ownPresets = m.presets; tags = m.tags; recFolder = m.recordFolder; theme(); render(); if (!S.settings.setupDone && devices.length) setup();
  },
  patch(m) { put(m.path, m.value); if (/^settings\.(record|midi|volume|start|replay)/.test(m.path) && page === 'settings' && !busy() || /^player\./.test(m.path) && page === 'sounds') renderPage(); if (/^settings\.(listen|replay$)/.test(m.path)) topbar(); if (/^strips\.\d+\.(source\.kind|color)$/.test(m.path)) redraw(); },
  devices(m) { devices = m.devices; fire('apps'); if (S && !S.settings.setupDone) setup(); else if (S && !busy()) { renderPage(); renderCard(); } },
  status(m) { const was = JSON.stringify(status.virtual); status = m; fire('status'); showUpdate(); wake(); if (was !== JSON.stringify(m.virtual)) { if (S && page === 'settings' && !busy()) renderPage(); if ($('#dlg').open && $('#dlg').dataset.setup) setup(true); } }
};
/** True while the user is typing or choosing something, so a refresh would interrupt them. */
const busy = () => ['#page', '#card'].some(x => $(x).contains(document.activeElement)) && document.activeElement.matches('input,select') || !!document.querySelector('.held');

/** Shared control behaviour: drag, wheel, arrows, double-click to reset, Shift for fine moves. With grab, a drag starts from the present value, so a click never makes a loud jump. */
function slider(el, x, spec, { label, grab }) {
  el.tabIndex = 0; el.setAttribute('role', 'slider'); el.setAttribute('aria-label', label); el.setAttribute('aria-valuemin', spec.min); el.setAttribute('aria-valuemax', spec.max);
  const nudge = d => write(x, +clamp(spec.log ? read(x) * 1.05 ** d : read(x) + d * (spec.step || (spec.max - spec.min) / 100), spec.min, spec.max).toFixed(4));
  el.onpointerdown = e => {
    if (e.button) return; el.setPointerCapture(e.pointerId); el.focus({ preventScroll: true }); el.classList.add('held'); let pos = spec.to(read(x)), last = e.clientX; const r = el.getBoundingClientRect(), size = Math.max(40, r.width);
    if (!grab && !e.shiftKey) { pos = clamp((e.clientX - r.left) / size, 0, 1); write(x, spec.from(pos)); }
    el.onpointermove = m => { const d = m.clientX - last; last = m.clientX; if (!d) return; pos = clamp(pos + d / size * (m.shiftKey ? .15 : 1), 0, 1); let v = spec.from(pos); if (spec.snap && Math.abs(v - spec.def) < spec.snap) v = spec.def; write(x, v); };
    el.onpointerup = el.onpointercancel = () => { el.onpointermove = el.onpointerup = el.onpointercancel = null; el.classList.remove('held'); };
  };
  el.ondblclick = () => write(x, spec.def); el.addEventListener('wheel', e => { const box = el.closest('.scrolls'); if (e.ctrlKey || box && box.scrollHeight > box.clientHeight + 1) return; e.preventDefault(); nudge(e.deltaY < 0 ? 1 : -1); }, { passive: false });
  el.addEventListener('keydown', e => { if (e.target !== el) return; const d = { ArrowUp: 1, ArrowRight: 1, ArrowDown: -1, ArrowLeft: -1, PageUp: 6, PageDown: -6 }[e.key]; if (d) { e.preventDefault(); e.stopPropagation(); nudge(d); } if (e.key === 'Home') { e.preventDefault(); write(x, spec.def); } });
}
/** A mix goes by its name. Only when two in the list share one does its place help to tell them apart. */
const mixName = i => S.buses[i].name + (S.buses.some((b, k) => k !== i && b.name === S.buses[i].name) ? ` ${tags[i]}` : '');
