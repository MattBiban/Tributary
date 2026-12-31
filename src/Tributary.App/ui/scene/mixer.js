'use strict';
/* The desk: microphones and virtual inputs on the left, mixes on the right. */
const PROCS = [['enhance', 'Enhance', 'Enhance voice'], ['denoise', 'Noise', 'Noise removal'], ['gate', 'Gate', 'Gate'], ['eq', 'EQ', 'Equaliser'], ['comp', 'Comp', 'Compressor'], ['limit', 'Limit', 'Limiter'], ['duck', 'Duck', 'Ducking']];
const KIND_ICON = { device: 'mic', loopback: 'speaker', app: 'screen', soundboard: 'pads', tone: 'wave', noise: 'wave', player: 'music', rest: 'web', dualSense: 'mic' };
const HINTS = { 'Also plays on its own device': 'You hear this twice: directly and through the mixer. Let Windows play into the mixer under Settings, or switch off its A mixes here.', 'You hear this directly': 'It plays straight to the same speakers, so the mixer leaves its own copy out there, and this fader only changes what others hear. To mix it, let Windows play into the mixer under Settings, then restart the app or choose Speakers (Tributary) in it.', 'You don’t hear this app': 'It plays into the mixer, but none of its A mixes is on. Switch on A1 to hear it.', 'You don’t hear these apps': 'They play into the mixer, but none of the A mixes is on here. Switch on A1 to hear them.', 'Windows doesn’t play here yet': 'Switch on “Windows plays into the mixer” under Settings, and every app without its own input arrives here.' };
/** What fits on a strip. The full sentence is in the tooltip. */
const SHORT = { 'Waiting for the app to start': 'App not running', 'Virtual mic is not plugged in': 'Not plugged in', 'Switch this mic on in Settings': 'Off in Settings', 'Another mix already uses this mic': 'Already in use', 'Another input already plays the soundboard': 'Already in use', 'Another input already plays files': 'Already in use', 'Another input already has everything else': 'Already in use', 'Another input already uses this microphone': 'Already in use', 'Controller not connected': 'Not connected', 'Reconnect the controller in Settings': 'See Settings', 'Plug in the controller, or switch on Wireless DualSense in Settings': 'Off in Settings', 'Also plays on its own device': 'You hear it twice', 'You hear this directly': 'Heard directly', 'You don’t hear this app': 'You don’t hear it', 'You don’t hear these apps': 'You don’t hear them', 'Windows doesn’t play here yet': 'Not used by Windows' };
/** True when only other people hear an input, or when the faders show one of their mixes. */
const toOthers = i => { const s = S.strips[i]?.sends; return view > 4 || view < 0 && !!s && !s.slice(0, 5).some(Boolean) && s.slice(5).some(Boolean); };
const meters = [], tops = {}; let gliding = false, busScope = null, justAdded = false, removed = 0; const forget = () => { removed = 0; };
/** Microphones and line inputs sit left of the virtual inputs. An empty input goes by its icon. */
const order = () => [...S.strips.keys()].sort((a, b) => isMic(S.strips[b]) - isMic(S.strips[a]) || a - b);

/** Faders move to their new places like the motor faders on a real desk, instead of jumping. */
function glide() { gliding = true; document.body.classList.add('fly'); clearTimeout(glide.t); glide.t = setTimeout(() => { gliding = false; document.body.classList.remove('fly'); }, 480); }

/** Selects a channel. With st, also opens the details at that step. */
function choose(kind, i, st) { sel = { kind, i }; if (st) { stage[kind] = st; tab = 'channel'; } document.querySelectorAll('.ch').forEach(c => c.classList.toggle('sel', c.dataset.k === kind + i)); tap(); if (st) raise(true); else if (tab === 'channel') renderPanel(); else renderTabs(); }
const tap = () => send({ c: 'tap', n: sel.kind === 'strips' ? sel.i : 100 + sel.i });
const pick = (kind, i) => ({ 'data-k': kind + i, onpointerdown: e => { if (!e.target.closest('.kt,.lanebar button') && (sel.kind !== kind || sel.i !== i)) choose(kind, i); }, ondblclick: e => { if (!e.target.closest('button,input,[role=slider]')) choose(kind, i, stage[kind]); } });
const nameBox = (p, label, on) => { const n = h('input.name', { 'aria-label': label + ' name', maxlength: 40, spellcheck: 'false', onchange: () => set(p, n.value.trim() || label), onkeydown: e => { e.stopPropagation(); if (e.key === 'Enter') n.blur(); } }); on(p, () => { if (document.activeElement !== n) n.value = get(p); n.title = get(p); }); return n; };

/** A slim fader with its meter, and the level in numbers below. In a mix view the number carries that mix's name. */
function mixCell(kind, i, name, path, on, more) {
  const key = kind + i, into = kind === 'strips' && view >= 0, val = h('div.val'), f = h('div.fader', { title: `${name}. Drag or scroll. Double-click for 0 dB` }, h('i'), h('b')), cv = h('canvas', { 'aria-hidden': 'true' }); let placed = false;
  const text = () => { if (!val.querySelector('input')) val.replaceChildren(into ? h('span.tag' + (view > 4 ? '.b' : ''), {}, tags[view]) : '', fade.fmt(get(path))); };
  const show = () => {
    const v = get(path); if (v == null) return; const y = (1 - fade.to(v)).toFixed(4), go = () => f.style.setProperty('--y', y);
    if (!placed && gliding && tops[key] != null && tops[key] !== y) { f.style.setProperty('--y', tops[key]); requestAnimationFrame(() => requestAnimationFrame(go)); } else go();
    placed = true; tops[key] = y; text(); f.setAttribute('aria-valuenow', +v.toFixed(1)); f.setAttribute('aria-valuetext', fade.fmt(v));
  };
  slider(f, path, fade, { vertical: true, label: `${name} level`, type: e => { if (!e) typeValue(val, path, fade, show); } }); editable(val, path, fade, show); on(path, show);
  meters.push({ cv, f, kind, i, hold: [-120, -120], show: [-120, -120], t: [0, 0], ...more }); return [h('div.mix', {}, f, cv), val];
}

/* ---------- lanes: fold, resize, move ---------- */
/** base is the standard width, see spread(). From wide on, the controls stand beside a fader of full height. */
const LANE = { strips: { base: 140, min: 124, wide: 290, max: 340, top: 520 }, buses: { base: 112, min: 100, wide: 200, max: 240, top: 360 } };
function size(el, kind, w) { el.style.width = w ? w + 'px' : ''; el.classList.toggle('wide', w >= LANE[kind].wide); }
/** Shares the window's width between the open lanes, so a wide window has no dead area and a small one still fits them. */
function spread() {
  if (!S) return; const own = (kind, l) => l.reduce((a, x) => a + (x.lane || 0), 0), free = l => l.filter(x => !x.lane).length, inn = S.strips.filter(s => !s.folded), out = S.buses.filter((b, i) => !b.folded && !idle(i)), slims = S.strips.length + 8 - inn.length - out.length;
  const none = [true, false].filter(m => !S.strips.some(s => isMic(s) === m)).length, room = innerWidth - 6 - slims * (innerWidth > 1240 ? 40 : 32) - none * 132 - own('strips', inn) - own('buses', out), a = free(inn), b = free(out), lane = a ? clamp(Math.floor((room - b * 112) / a), 128, 186) : 140, mix = b ? clamp(Math.floor((room - a * lane) / b), 112, 140) : 112;
  LANE.strips.base = lane; LANE.buses.base = mix; document.body.style.setProperty('--lane', lane + 'px'); document.body.style.setProperty('--mix', mix + 'px');
}
addEventListener('resize', spread);
/** Folds a lane to a slim column, or opens it again. A mix without a device folds by itself once nothing in it is selected. */
function fold(kind, i, on) { if (on && kind === 'buses' && i && !S.buses[i].device) choose('buses', 0); else set(`${kind}.${i}.folded`, on); if (!on) choose(kind, i); render(); if (sel.kind === kind && sel.i === i) document.querySelector(`[data-k="${kind + i}"] ${on ? '.open' : '.lanebar button'}`)?.focus({ preventScroll: true }); }
/** The lanes that share a group with this one, from left to right. */
const mixes = (a = 0, z = 8) => { const o = S.settings.layout?.mixOrder || [], all = S.buses.map((_, i) => i); return (all.every(i => o.includes(i)) ? o : all).filter(i => i >= a && i < z); };
const beside = (kind, i) => kind === 'buses' ? i < 5 ? mixes(0, 5) : mixes(5, 8) : order().filter(k => isMic(S.strips[k]) === isMic(S.strips[i]));
function place(kind, i, by) { const l = beside(kind, i), at = l.indexOf(i), to = clamp(at + by, 0, l.length - 1); if (to === at) return; send(kind === 'buses' ? { c: 'moveMix', i, by: to - at } : { c: 'moveStrip', id: S.strips[i].id, by: l[to] - i }); }
/** Dragging the handle carries the lane along while its neighbours make room. */
function movable(el, handle, kind, i) {
  handle.addEventListener('pointerdown', e => {
    if (e.button || e.target.closest('.lanebar button,.m')) return; const lane = el.parentElement, all = [...lane.children], from = all.indexOf(el), box = all.map(c => c.getBoundingClientRect()), desk = lane.closest('#strips,#outputs'), x0 = e.clientX + desk.scrollLeft, me = box[from]; let to = from, live = false;
    const move = m => {
      const d = m.clientX + desk.scrollLeft - x0; if (!live) { if (Math.abs(d) < 6) return; live = true; handle.setPointerCapture(e.pointerId); lane.classList.add('sorting'); el.classList.add('moving'); }
      const edge = desk.getBoundingClientRect(); if (m.clientX > edge.right - 40) desk.scrollLeft += 12; else if (m.clientX < edge.left + 40) desk.scrollLeft -= 12;
      to = from; box.forEach((b, k) => { const mid = b.left + b.width / 2; if (k > from && me.right + d > mid) to = k; else if (k < from && me.left + d < mid && k < to) to = k; });
      all.forEach((c, k) => { const x = k === from ? d : k > from && k <= to ? -me.width : k < from && k >= to ? me.width : 0; c.style.transform = x ? `translateX(${x}px)` : ''; });
    };
    const end = u => {
      removeEventListener('pointermove', move); removeEventListener('pointerup', end); removeEventListener('pointercancel', end); if (!live) return; const rest = () => { lane.classList.remove('sorting'); el.classList.remove('moving'); all.forEach(c => c.style.transform = ''); };
      const stop = c => { c.stopPropagation(); c.preventDefault(); }; addEventListener('click', stop, { capture: true, once: true }); setTimeout(() => removeEventListener('click', stop, true), 60);
      // The lane waits in its new place until the mixer has moved it, which redraws the desk.
      if (u.type === 'pointerup' && to !== from) { el.style.transform = `translateX(${to > from ? box[to].right - me.right : box[to].left - me.left}px)`; place(kind, i, to - from); setTimeout(rest, 700); } else rest();
    };
    addEventListener('pointermove', move); addEventListener('pointerup', end); addEventListener('pointercancel', end);
  });
}
/** The bar on top of a lane, and the edge that resizes it. */
function laneTools(el, kind, i, name, on, extra) {
  const p = `${kind}.${i}.lane`, L = LANE[kind], wide = () => get(p) >= L.wide, big = h('button', { onclick: () => set(p, wide() ? 0 : L.max) }), edge = h('div.edge', { title: 'Drag to resize this lane. Double-click for the standard width' });
  const bar = h('div.lanebar', { title: 'Drag to move this lane' }, icon('grip'), h('button', { title: 'Minimise', 'aria-label': `Minimise ${name}`, onclick: () => fold(kind, i, true) }, icon('min')), big, extra);
  on(p, () => { size(el, kind, get(p) || 0); spread(); big.replaceChildren(icon(wide() ? 'restore' : 'max')); big.title = wide() ? 'Standard size' : 'Maximise'; big.setAttribute('aria-label', `${big.title}: ${name}`); });
  edge.onpointerdown = e => {
    if (e.button) return; e.stopPropagation(); e.preventDefault(); edge.setPointerCapture(e.pointerId); const x0 = e.clientX, w0 = el.offsetWidth; let w = null;
    edge.onpointermove = m => { const x = w0 + m.clientX - x0; if (w == null && Math.abs(x - w0) < 3) return; w = x < L.min - 36 ? -1 : Math.abs(x - L.base) < 8 ? 0 : clamp(Math.round(x), L.min, L.top); el.classList.toggle('going', w < 0); size(el, kind, w < 0 ? L.min : w); };
    edge.onpointerup = edge.onpointercancel = () => { edge.onpointermove = edge.onpointerup = edge.onpointercancel = null; el.classList.remove('going'); if (w == null) return; if (w < 0) { size(el, kind, get(p) || 0); fold(kind, i, true); } else set(p, w); };
  };
  edge.ondblclick = e => { e.stopPropagation(); set(p, 0); }; el.prepend(bar); el.append(edge); movable(el, bar, kind, i); return el;
}
/** A folded lane keeps its name, meter and mute. */
function slim(kind, i, name, mark, on) {
  const p = `${kind}.${i}`, cv = h('canvas', { 'aria-hidden': 'true' }), warn = h('span.warn', { hidden: true }, icon('warn')), open = h('button.open', { title: `Open ${name}. Drag to move it`, 'aria-label': `Open ${name}`, onclick: () => fold(kind, i, false) }, mark, warn, h('span.up', {}, name), cv);
  const el = h('div.ch.slim.folded' + (kind === 'buses' ? i > 4 ? '.bus.b' : '.bus' : '') + (sel.kind === kind && sel.i === i ? '.sel' : ''), { 'data-k': kind + i }, open, toggle('.m', 'Mute', p + '.mute', `Mute ${name}`, on)); meters.push({ cv, kind, i, slim: true, hold: [-120, -120], show: [-120, -120], t: [0, 0] });
  on(p + '.mute', () => el.classList.toggle('muted', !!get(p + '.mute'))); on('status', () => { const t = status[kind][i]?.error || ''; warn.hidden = !t; warn.title = t; }); movable(el, open, kind, i); return el;
}
const foldAll = (kind, list) => { const on = list.some(i => !S[kind][i].folded); list.forEach(i => set(`${kind}.${i}.folded`, on)); render(); };
const foldButton = (kind, list, what) => { const on = list.some(i => !S[kind][i].folded), t = `${on ? 'Minimise' : 'Open'} all ${what}`; return list.length > 1 && h('button.new.all', { title: t, 'aria-label': t, onclick: () => foldAll(kind, list) }, icon(on ? 'min' : 'max')); };
/** The desk's own measures: room for the controls above the faders, and the height of the detail panel. */
function layout() {
  const l = S.settings.layout || {}, b = document.body, px = (k, v) => v ? b.style.setProperty(k, v) : b.style.removeProperty(k); b.classList.toggle('faders', l.knobs === 0); px('--shape', l.knobs > 0 && Math.max(76, l.knobs) + 'px'); knobsButton(); px('--panel', l.panel > 0 && `clamp(180px,${l.panel}px,100vh - 310px)`);
}
/** One button hides the knobs and pads on every strip, for the plain desk with only faders and routes. */
function knobsButton() { if (!S) return; const on = S.settings.layout?.knobs !== 0, b = $('#knobs'), small = $('main').clientHeight < 480, t = small ? 'Close the details or make the window taller to show the knobs' : `${on ? 'Hide' : 'Show'} the knobs and pads on every strip`; b.disabled = small; b.setAttribute('aria-pressed', on); b.title = t; b.setAttribute('aria-label', t); }
$('#knobs').append(icon('knob'), h('span', {}, 'Knobs')); $('#knobs').onclick = () => { const p = 'settings.layout.knobs', k = get(p); if (k !== 0) knobsButton.was = k; set(p, k !== 0 ? 0 : knobsButton.was || -1); };
new ResizeObserver(() => knobsButton()).observe($('main'));
/** The line between an input's controls and its fader. It moves for every lane at once, so the faders stay level. */
function splitter(el) {
  const s = h('div.split', { title: 'Drag for longer or shorter faders. Double-click for the standard' }), p = 'settings.layout.knobs';
  s.onpointerdown = e => { if (e.button) return; e.stopPropagation(); e.preventDefault(); s.setPointerCapture(e.pointerId); const y0 = e.clientY, h0 = el.querySelector('.shape').offsetHeight, room = h0 + el.querySelector('.mix').offsetHeight - 120; let v = null; s.onpointermove = m => { const x = h0 + m.clientY - y0; if (v == null && Math.abs(x - h0) < 3) return; v = x < 60 ? 0 : x < 124 ? 76 : clamp(Math.round(x), 130, Math.max(130, room)); put(p, v); }; s.onpointerup = s.onpointercancel = () => { s.onpointermove = s.onpointerup = s.onpointercancel = null; if (v != null) set(p, v); }; };
  s.ondblclick = e => { e.stopPropagation(); set(p, -1); }; return s;
}

/* ---------- what sits above an input's fader ---------- */
const toneSpec = { ...lin(-12, 12, 0, v => (v > 0 ? '+' : v < 0 ? '−' : '') + Math.abs(v).toFixed(1), .5), snap: .4 }, amount = lin(0, 10, 0, v => v ? v.toFixed(1) : 'Off', .5), wet = { ...lin(0, 1, 0, v => v ? pct(v) : 'Off', .05), pc: true };
/** One knob for a whole processing step: 0 switches it off, and higher values move the setting that matters most. */
const AMOUNT = { denoise: ['amount', v => v / 10, x => x * 10], gate: ['threshold', v => 4.5 * v - 70, x => (x + 70) / 4.5], comp: ['threshold', v => -8 - 3 * v, x => (-8 - x) / 3] };
function step(p, k) {
  const q = `${p}.${k}`, [f, to, from] = AMOUNT[k], y = `${q}.${f}`;
  return { deps: [q + '.on', y], get: () => get(q + '.on') ? clamp(from(get(y)), .1, 10) : 0, set: v => { const on = v >= .1; if (get(q + '.on') !== on) set(q + '.on', on); if (!on) return; set(y, +to(v).toFixed(3)); if (k === 'comp') set(q + '.makeup', +(v * .8).toFixed(2)); } };
}
/** Bass and treble turned up together cancel out on the pad, so its middle alone doesn't mean untouched. */
const plain = p => { const t = get(p + '.tone'); return !t || !t.bass && !t.mid && !t.treble; };
const colourPad = (p, name) => pad2(`Colour of ${name}`, ['Present', 'Warm', 'Bright', 'Soft'], { deps: ['bass', 'mid', 'treble'].map(k => `${p}.tone.${k}`), rest: () => plain(p), get: () => { const t = get(p + '.tone'); return t ? [clamp((t.treble - t.bass) / 16, -1, 1), clamp(t.mid / 8, -1, 1)] : [0, 0]; }, set: (x, y) => { set(p + '.tone.bass', -8 * x || 0); set(p + '.tone.treble', 8 * x); set(p + '.tone.mid', 8 * y); } }, (x, y) => !x && !y ? plain(p) ? 'Neutral' : 'Custom tone' : [x && `${pct(Math.abs(x))} ${x < 0 ? 'warm' : 'bright'}`, y && `${pct(Math.abs(y))} ${y < 0 ? 'soft' : 'present'}`].filter(Boolean).join(', '));
const placePad = (p, name) => pad2(`Position of ${name}`, ['Front', 'L', 'R', 'Rear'], { deps: [p + '.pan', p + '.depth'], get: () => [get(p + '.pan') || 0, -get(p + '.depth') || 0], set: (x, y) => { set(p + '.pan', x); set(p + '.depth', -y || 0); } }, (x, y) => !x && !y ? 'Centre' : [x && panFmt(x), y && `${pct(Math.abs(y))} ${y < 0 ? 'rear' : 'front'}`].filter(Boolean).join(', '));

/** The apps that play into this input, each with its own Windows volume. */
function playing(i) {
  const box = h('div.here'), rows = new Map(), dev = devices.length ? id => devices.find(d => d.id === id) : () => null;
  const here = a => {
    const s = S.strips[i]?.source, out = a.route ? dev(a.route) : devices.find(d => !d.isInput && d.isDefault), on = id => !!out && (id === 'default' ? out.isDefault : out.id === id);
    return !s ? false : s.kind === 'app' ? a.id === s.id : s.kind === 'rest' ? on(own('in')?.id || 'default') && !S.strips.some(x => x.source.kind === 'app' && x.source.id === a.id) : s.kind === 'loopback' && on(s.id);
  };
  const row = a => {
    let v = a.volume, held = 0; const fill = h('i'), el = h('div.app1', {}, fill, h('span', {}, a.name)), spec = lin(0, 1, 1, pct, .05);
    const show = () => { fill.style.width = v * 100 + '%'; el.setAttribute('aria-valuenow', +v.toFixed(2)); el.setAttribute('aria-valuetext', pct(v)); el.title = `${a.name}, ${pct(v)}. Drag to change its volume`; };
    slider(el, { get: () => v, set: x => { v = x; held = Date.now(); send({ c: 'appVolume', id: a.id, volume: x }); show(); }, deps: [] }, spec, { label: `Volume of ${a.name}`, wheel: () => box.scrollHeight <= box.clientHeight }); show();
    return { el, update(n) { el.classList.toggle('playing', n.active && !n.mute); if (Date.now() - held > 1500) { v = n.volume; show(); } } };
  };
  watch('apps', () => {
    const src = S.strips[i]?.source; if (!src) return; const list = apps.filter(here).sort((a, b) => b.active - a.active); for (const [k, r] of rows) if (!list.some(a => a.id === k)) { r.el.remove(); rows.delete(k); }
    for (const a of list) { if (!rows.has(a.id)) { const r = row(a); rows.set(a.id, r); box.append(r.el); } rows.get(a.id).update(a); }
    let none = box.querySelector('p'); if (list.length) none?.remove(); else { if (!none) box.append(none = h('p.dim')); none.textContent = src.kind === 'app' ? 'Waiting for the app' : 'No app plays here yet'; }
  });
  return box;
}
function padsHere() { const f = S.pads.map((p, i) => [p, i]).filter(([p]) => p.file); return h('div.here.hits', {}, f.length ? f.map(([p, i]) => h('button', { 'data-pad': i, title: `Play ${p.name}`, onclick: () => send({ c: 'padPlay', i }) }, p.name)) : h('button', { onclick: () => { tab = 'sounds'; raise(true); } }, icon('plus'), 'Add sounds')); }
function playerHere() { const go = (ic, t, c) => h('button', { title: t, 'aria-label': t, onclick: () => send(c) }, icon(ic)), name = h('p.dim'); watch('player.index', () => { const n = S.player.files[S.player.index]; name.textContent = n ? fileName(n) : 'Add files under Sounds'; name.title = n || ''; }); return h('div.here', {}, h('div.row', {}, go('prev', 'Previous', { c: 'playerStep', by: -1 }), go('play', 'Play or pause', { c: 'playerToggle' }), go('next', 'Next', { c: 'playerStep', by: 1 })), name); }

function strip(s, i) {
  if (s.folded) return slim('strips', i, s.name, icon(CHANNEL_ICONS[s.color]), watch);
  const p = `strips.${i}`, mic = isMic(s), kind = s.source.kind, slot = h('button.slot', { onclick: () => sourceDialog(i) }), note = h('div.note'), into = view >= 0, more = st => () => choose('strips', i, st);
  const sends = s.sends.map((_, b) => toggle((b > 4 ? '.b' : '.a') + (b === view ? '.now' : ''), tags[b][1], `${p}.sends.${b}`, `Send ${s.name} to ${mixName(b)}`));
  const chips = h('div.chips', {}, PROCS.filter(([k]) => k !== 'enhance' || mic).map(([k, t, long]) => { const b = toggle(k === 'enhance' ? '.whole' : ['denoise', 'gate', 'comp'].includes(k) ? '.plain' : mic && k === 'duck' ? '.rare' : '', k === 'enhance' ? h('span', {}, t, h('span', {}, ' voice')) : t, `${p}.${k}.on`, `${long} on or off for ${s.name}`); b.addEventListener('click', () => { stage.strips = k; if (opened && tab === 'channel') renderPanel(); }); return b; }));
  const T = (n, k) => knob(n, `${p}.tone.${k}`, toneSpec, `${n} of ${s.name}`, watch, more('input')), A = (n, k, long) => knob(n, step(p, k), amount, `${long} on ${s.name}`, watch, more(k));
  const fx = (n, k) => h('div.wet', {}, knob(n, `${p}.${k}`, wet, `${n} on ${s.name}`, watch, more('fx')), toggle('.post', 'Post', `${p}.${k}Post`, `${n} follows the fader of ${s.name}. Off keeps the ${n.toLowerCase()} at full level when the fader is down`));
  const shape = mic ? [h('div.knobs', {}, A('Comp', 'comp', 'Compressor'), A('Gate', 'gate', 'Gate'), A('Noise', 'denoise', 'Noise removal')), colourPad(p, s.name), h('div.knobs.two.more', {}, fx('Reverb', 'reverb'), fx('Echo', 'delay'))]
    : [h('div.knobs', {}, T('Bass', 'bass'), T('Mid', 'mid'), T('Treble', 'treble')), placePad(p, s.name), kind === 'soundboard' ? padsHere() : kind === 'player' ? playerHere() : ['app', 'loopback', 'rest'].includes(kind) ? playing(i) : h('div.here')];
  const el = h('div.ch' + (mic ? '.mic' : '') + (sel.kind === 'strips' && sel.i === i ? '.sel' : ''), pick('strips', i),
    h('header', {}, h('button.ico', { title: 'Change icon', 'aria-label': `Change icon of ${s.name}`, onclick: () => { set(p + '.color', (get(p + '.color') + 1) % 8); render(); } }, icon(CHANNEL_ICONS[s.color])), nameBox(p + '.name', `Input ${i + 1}`, watch)), slot, note,
    h('div.shape', {}, chips, shape),
    mixCell('strips', i, into ? `${s.name} in ${mixName(view)}` : s.name, into ? `${p}.sendGain.${view}` : p + '.gain', watch),
    h('div.routes', {}, h('span', { title: 'Mixes you hear' }, 'A'), h('div', {}, sends.slice(0, 5)), h('span.b', { title: 'Mixes others hear' }, 'B'), h('div', {}, sends.slice(5))),
    h('div.ms', {}, toggle('.m', 'Mute', p + '.mute', `Mute ${s.name}`), toggle('.s', 'Solo', p + '.solo', `Solo ${s.name}. Only changes the A mixes you hear`), mic ? toggle('.o', 'Mono', p + '.mono', `Play ${s.name} the same left and right`) : toggle('.o', 'M.C', p + '.noCentre', `Mute centre. Takes the voice out of a song on ${s.name} and keeps the bass`)));
  laneTools(el, 'strips', i, s.name, watch, h('button.bin', { title: `Delete ${s.name}`, 'aria-label': `Delete ${s.name}`, onclick: () => removeInput(i) }, icon('bin'))); el.querySelector('.mix').before(splitter(el));
  watch(p + '.mute', () => el.classList.toggle('muted', !!get(p + '.mute'))); watch(p + '.solo', soloed); if (into) watch(`${p}.sends.${view}`, () => el.classList.toggle('out', !get(`${p}.sends.${view}`)));
  s.sends.forEach((_, b) => watch(`${p}.sends.${b}`, () => el.classList.toggle('others', toOthers(i))));
  // Knobs replace the small buttons for noise, gate and compressor on microphones. Elsewhere, the note says when one of them is on.
  const busy = () => mic || get('settings.layout.knobs') === 0 ? '' : PROCS.filter(([k]) => ['denoise', 'gate', 'comp'].includes(k) && get(`${p}.${k}.on`)).map(x => x[1]).join(', ');
  const tell = () => {
    const st = status.strips[i] || {}, src = get(p + '.source'); if (!src) return; const empty = src.kind === 'none', text = empty ? 'Choose source' : src.kind === 'device' || src.kind === 'loopback' ? deviceName(src.label).model || 'Windows default' : src.label || { tone: 'Test tone', noise: 'Pink noise', soundboard: 'Soundboard', player: 'Audio player', rest: 'Everything else' }[src.kind] || src.id;
    slot.replaceChildren(icon(empty ? 'plus' : KIND_ICON[src.kind] || 'wave'), h('span', {}, text)); slot.title = empty ? 'Choose where this input gets its sound' : src.label || text; slot.classList.toggle('none', empty);
    const loop = st.dry || s.sends.some((x, b) => x && (st.blocked & ~st.direct) >> b & 1), n = st.error || loop && 'Feedback blocked' || st.hint || '', does = n ? '' : busy(); note.textContent = n ? SHORT[n] || n : does && does + ' on'; note.classList.toggle('lit', !!does); note.classList.toggle('bad', !!st.error || loop);
    note.title = loop ? 'This input captures the same place it would play to, so that route is held off.' : st.error || (src.kind === 'loopback' ? 'This capture follows the device’s Windows volume. Set that device to 100% for full level.' : HINTS[st.hint] || n || does && `${does} on. Change it in the details below`); sends.forEach((x, b) => x.classList.toggle('blocked', !!(st.blocked >> b & 1)));
  };
  for (const d of ['status', 'settings.layout.knobs', ...['denoise', 'gate', 'comp'].map(k => `${p}.${k}.on`)]) watch(d, tell);
  return el;
}

/* ---------- mixes ---------- */
/** A mix nobody uses yet folds to a slim column, which leaves the room to the ones in use. */
const idle = i => i > 0 && !S.buses[i].device && !(sel.kind === 'buses' && sel.i === i);
function bus(b, i, on) {
  const p = `buses.${i}`, you = i < 5, cls = 'div.ch.bus' + (you ? '' : '.b') + (sel.kind === 'buses' && sel.i === i ? '.sel' : '');
  if (b.folded) return slim('buses', i, b.name, h('span.tag', {}, tags[i]), on);
  if (idle(i)) { const cv = h('canvas', { 'aria-hidden': 'true' }); meters.push({ cv, kind: 'buses', i, slim: true, hold: [-120, -120], show: [-120, -120], t: [0, 0] }); return h('button' + cls.slice(3) + '.slim', { title: `Set up ${mixName(i)}`, onclick: () => { choose('buses', i); renderBuses(); outputDialog(i); } }, h('span.tag', {}, tags[i]), h('span.up', {}, b.name), cv, icon('plus')); }
  const slot = h('button.slot', { onclick: () => outputDialog(i) }), note = h('div.note'), loud = h('b', {}, '−∞'), chip = (k, t, long, st) => { const x = toggle('', t, `${p}.${k}`, `${long} on or off for ${mixName(i)}`, on); x.addEventListener('click', () => { stage.buses = st; if (opened && tab === 'channel') renderPanel(); }); return x; };
  const el = h(cls, pick('buses', i), h('header', {}, h('span.tag', {}, tags[i]), nameBox(p + '.name', tags[i], on)), slot, note,
    h('div.shape', {}, h('div.chips', {}, chip('eq.on', 'EQ', 'Equaliser', 'eq'), chip('comp.on', 'Comp', 'Compressor', 'comp'), chip('limiter', 'Limit', 'Limiter', 'limiter'), chip('mono', 'Mono', 'Mono', 'out')), h('div.loud', { title: `How loud ${mixName(i)} sounds, over the last 3 seconds. Streams aim for about −14 LUFS` }, loud, h('span.dim', {}, 'LUFS'))),
    mixCell('buses', i, mixName(i), p + '.gain', on, { loud }),
    h('div.ms', {}, toggle('.m', 'Mute', p + '.mute', `Mute ${mixName(i)}`, on), i ? h('button.l', { title: `Hear ${mixName(i)} on A1, to check what it sounds like`, onclick: () => listen(i) }, icon('head')) : null));
  laneTools(el, 'buses', i, mixName(i), on); on(p + '.mute', () => el.classList.toggle('muted', !!get(p + '.mute')));
  if (i) on('settings.listen', () => { const x = el.querySelector('.l'), y = S.settings.listen === i; x.classList.toggle('on', y); x.setAttribute('aria-pressed', y); x.setAttribute('aria-label', `Listen to ${mixName(i)}`); });
  on('status', () => { const st = status.buses[i] || {}, d = get(p + '.device'), t = d ? d.startsWith('mic:') ? 'Virtual mic' : deviceName(get(p + '.deviceLabel')).model || 'Default' : 'No device'; slot.replaceChildren(icon(!d ? 'plus' : d.startsWith('mic:') ? 'mic' : 'speaker'), h('span', {}, t)); slot.title = d ? get(p + '.deviceLabel') || 'Windows default' : 'Choose where this mix plays'; slot.classList.toggle('none', !d); const fx = effectsNote(i, ' under Output in the details'); note.textContent = SHORT[st.error] || st.error || (fx && 'Windows effects'); note.classList.toggle('bad', !!st.error); note.title = st.error || fx; });
  return el;
}

/* ---------- adding, deleting, solo, listening ---------- */
function addInput(mic) { if (S.strips.length >= 16) return toast('16 inputs is the maximum. Delete one first.', true); justAdded = true; const add = { c: 'addStrip', color: mic ? 0 : 1 + S.strips.filter(s => !isMic(s)).length % 7, name: mic ? 'Mic' : '' }; send(mic ? asMic(add) : add); }
function removeInput(i) { const s = S.strips[i]; if (!s) return; removed++; send({ c: 'removeStrip', id: s.id }); toast(`Deleted ${s.name}`, false, ['Undo', undoRemove]); }
function undoRemove() { if (removed < 1) return; removed--; send({ c: 'restoreStrip' }); }
/** Marks the inputs that a solo elsewhere is keeping out of the A mixes. */
function soloed() { const any = S.strips.some(s => s.solo); document.querySelectorAll('#strips .ch').forEach(c => c.classList.toggle('cut', any && !S.strips[+c.dataset.k.slice(6)]?.solo)); }
const listen = i => { set('settings.listen', S.settings.listen === i ? -1 : i); listening(); };
function listening() { const i = S.settings.listen, b = $('#listening'); b.hidden = i < 1; if (i > 0) { b.replaceChildren(icon('head'), `Hearing ${mixName(i)}`, icon('close')); b.title = 'Go back to your own mix'; b.onclick = () => listen(i); } }

/* ---------- drawing the desk ---------- */
function renderBuses() {
  busScope?.(); for (let k = meters.length; k--;) if (meters[k].kind === 'buses') meters.splice(k, 1); const x = $('#outputs').scrollLeft;
  busScope = scope(on => $('#outputs').replaceChildren(...[[0, 5, 'head', 'You hear'], [5, 8, 'cast', 'Others hear']].map(([a, z, ic, t]) => h('div.side' + (a ? '.b' : ''), {}, h('div.bar', {}, icon(ic), t, foldButton('buses', mixes(a, z).filter(i => S.buses[i].device), a ? 'mixes others hear' : 'mixes you hear')), h('div.lane', {}, mixes(a, z).map(i => bus(S.buses[i], i, on)))))));
  $('#outputs').scrollLeft = x; renderViews(); spread();
}
function renderViews() {
  const item = (i, t, title) => h('button', { 'aria-pressed': String(view === i), 'aria-label': title, title, class: i > 4 ? 'b' : null, onclick: () => { if (view === i) return; view = i; glide(); render(); } }, t);
  $('#views').replaceChildren(h('span.dim', {}, 'Faders show'), h('div.seg', { role: 'group', 'aria-label': 'What the faders show' }, item(-1, 'Input levels', 'How loud each input is everywhere'), S.buses.map((b, i) => idle(i) && view !== i ? null : item(i, tags[i], `How loud each input is in ${mixName(i)}`))));
  $('#inputs').classList.toggle('mixing', view >= 0); $('#inputs').classList.toggle('others', view > 4);
}
function group(mic) {
  const list = order().filter(i => isMic(S.strips[i]) === mic), full = S.strips.length >= 16;
  return h('div.side', {}, h('div.bar', {}, icon(mic ? 'mic' : 'plug'), mic ? 'Inputs' : 'Virtual inputs', h('button.new', { onclick: () => addInput(mic), disabled: full, 'aria-label': mic ? 'Add a microphone' : 'Add a virtual input', title: full ? '16 inputs is the maximum' : mic ? 'Add a microphone or line input' : 'Add an app, everything else, a device or a file player' }, icon('plus')), foldButton('strips', list, mic ? 'inputs' : 'virtual inputs')),
    h('div.lane', {}, list.length ? list.map(i => strip(S.strips[i], i)) : h('div.nothing', {}, mic ? 'No microphone yet.' : 'No virtual input yet.', h('button', { onclick: () => addInput(mic) }, icon('plus'), 'Add'))));
}
function render() {
  watchers.clear(); busScope = null; panelScope = null; meters.length = 0; const x = $('#strips').scrollLeft; if (sel.kind === 'strips' && sel.i >= S.strips.length) sel = S.strips.length ? { kind: 'strips', i: S.strips.length - 1 } : { kind: 'buses', i: 0 };
  $('#strips').replaceChildren(group(true), group(false)); soloed();
  renderBuses(); $('#strips').scrollLeft = x; $('#sceneBtn').replaceChildren(icon('scene'), h('span', {}, scene === 'Default' || scenes.includes(scene) ? scene : 'Scenes'), icon('down')); listening(); tap(); renderPanel(); spread();
}
/** The app lists on the desk refresh while they can be seen. */
setInterval(() => { if (S && !document.hidden && !$('#dlg').open && document.querySelector('.here')?.offsetParent && S.strips.some(s => ['app', 'loopback', 'rest'].includes(s.source.kind))) send({ c: 'apps' }); }, 3000);
