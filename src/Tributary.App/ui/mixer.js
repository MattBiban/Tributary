'use strict';
/* The mixer: sounds on the left, whoever hears them on the right. The streams between them are drawn in streams.js. */
const KIND_ICON = { device: 'mic', loopback: 'speaker', app: 'screen', soundboard: 'pads', tone: 'wave', noise: 'wave', player: 'music', rest: 'web', dualSense: 'mic' };
const HINTS = { 'Also plays on its own device': 'You hear this twice: directly and through the mixer. Let Windows play into the mixer under Settings, or cut its stream to the place where you listen.', 'You hear this directly': 'It plays straight to the same speakers, so the mixer leaves its own copy out there, and this volume only changes what others hear. To mix it, let Windows play into the mixer under Settings, then restart the app or choose Speakers (Tributary) in it.', 'You don’t hear this app': 'It plays into the mixer, but nothing takes it to the place where you listen. Switch that on below.', 'You don’t hear these apps': 'They play into the mixer, but nothing takes them to the place where you listen. Switch that on below.', 'Windows doesn’t play here yet': 'Switch on “Windows plays into the mixer” under Settings, and every app without its own input arrives here.', 'Waiting for the app to start': 'Start the app and its sound arrives here by itself.' };
/** What fits next to a name. The card has the full sentence. */
const SHORT = { 'Waiting for the app to start': 'Not running', 'Virtual mic is not plugged in': 'Not plugged in', 'Switch this mic on in Settings': 'Off in Settings', 'Another mix already uses this mic': 'Already in use', 'Another input already plays the soundboard': 'Already in use', 'Another input already plays files': 'Already in use', 'Another input already has everything else': 'Already in use', 'Another input already uses this microphone': 'Already in use', 'Controller not connected': 'Not connected', 'Reconnect the controller in Settings': 'See Settings', 'Plug in the controller, or switch on Wireless DualSense in Settings': 'Off in Settings', 'Also plays on its own device': 'Heard twice', 'You hear this directly': 'Heard directly', 'You don’t hear this app': 'You don’t hear it', 'You don’t hear these apps': 'You don’t hear it', 'Windows doesn’t play here yet': 'Not used yet' };
const FEEDBACK = 'This sound comes from the same place it would play to, so that stream is held off.';
/** True when only other people hear a sound. */
const toOthers = i => { const s = S.strips[i]?.sends; return !!s && !s.slice(0, 5).some(Boolean) && s.slice(5).some(Boolean); };
/** A mix shows up once it has a device or a sound goes there. The first one is always there, because it is yours. */
const shown = i => !i || !!S.buses[i].device || S.strips.some(s => s.sends[i]) || card && sel.kind === 'buses' && sel.i === i;
const mixes = (all = false) => { const o = S.settings.layout?.mixOrder || [], n = S.buses.map((_, i) => i); return (n.every(i => o.includes(i)) ? o : n).filter(i => all || shown(i)); };
/** Nobody hears a mix without a device, unless it is recorded, kept for a replay, or listened in on. */
const reaches = i => !!S.buses[i].device || S.settings.recordBuses[i] && M?.rec >= 0 || S.settings.replay && S.settings.replayBus === i || S.settings.listen === i;
const itemOf = e => { const x = e?.closest?.('.src,.dst'); return x && { kind: x.classList.contains('src') ? 'strips' : 'buses', i: +x.dataset.i }; }, elOf = (kind, i) => document.querySelector(`.${kind === 'strips' ? 'src' : 'dst'}[data-i="${i}"]`);
/** Everything that shows a live level: the bars, and from there the streams. */
const bars = []; let hot = null, toScope = null, together = '';

/** A volume and the sound itself in one bar. The dim part is how loud it is set, the bright part is what plays right now. */
function level(kind, i, name, on) {
  const p = `${kind}.${i}.gain`, el = h('div.level', { title: `${name} volume. Drag or scroll, double-click for 0 dB` }, h('i', {}, h('u'), h('u')), h('b')), val = h('span.val');
  const show = () => { const v = get(p); if (v == null) return; el.style.setProperty('--p', fade.to(v).toFixed(4)); if (!val.querySelector('input')) val.textContent = fade.fmt(v); el.setAttribute('aria-valuenow', +v.toFixed(1)); el.setAttribute('aria-valuetext', fade.fmt(v)); };
  slider(el, p, fade, { label: `${name} volume`, grab: true }); editable(val, p, fade, show); on(p, show); bars.push({ el, kind, i, show: -120, clip: -1e9 }); return [el, val];
}
function muteButton(kind, i, name, ic, on) { const p = `${kind}.${i}.mute`, b = h('button.ic', { onclick: () => set(p, !get(p)) }, icon(ic)); on(p, () => { const y = !!get(p); b.setAttribute('aria-pressed', y); b.setAttribute('aria-label', `Mute ${name}`); b.title = y ? `Unmute ${name}` : `Mute ${name}`; elOf(kind, i)?.classList.toggle('off', y); }); return b; }
const nameOf = (kind, i, on) => { const b = h('button.name', { title: 'Open its settings', onclick: () => openCard(kind, i) }); on(`${kind}.${i}.name`, () => b.textContent = get(`${kind}.${i}.name`)); return b; };
const hover = (kind, i) => ({ onpointerenter: () => { hot = { kind, i }; wake(); }, onpointerleave: () => { hot = null; wake(); } });

/* ---------- sounds ---------- */
function sound(s, i) {
  const p = `strips.${i}`, note = h('span.note'), [bar, val] = level('strips', i, s.name, watch), solo = h('button.solo', { title: 'Hear everything again', onclick: () => set(p + '.solo', false) }, 'Solo'), port = h('span.port', { title: `Drag to whoever should hear ${s.name}` });
  const el = h('div.src' + (s.mute ? '.off' : ''), { 'data-i': i, 'data-id': s.id, ...hover('strips', i) }, muteButton('strips', i, s.name, CHANNEL_ICONS[s.color], watch), nameOf('strips', i, watch), h('span.side', {}, note, val, solo), bar, port);
  port.onpointerdown = e => { if (!e.button) pull(i, e); }; movable(el, 'strips', i);
  const tell = () => { const st = status.strips[i] || {}, empty = get(p + '.source')?.kind === 'none', n = empty ? 'No source' : trouble(i) || st.hint || ''; note.textContent = SHORT[n] || n; note.title = n; note.classList.toggle('bad', !empty && !!trouble(i) && st.error !== 'Waiting for the app to start'); };
  for (const d of ['status', p + '.source']) watch(d, tell); watch(p + '.solo', () => { solo.hidden = !get(p + '.solo'); }); return el;
}
/** What keeps a sound from arriving, or from being let through. */
function trouble(i) { const st = status.strips[i] || {}, s = S.strips[i]; return st.error || (st.dry || s.sends.some((x, b) => x && (st.blocked & ~st.direct) >> b & 1) ? 'Feedback blocked' : ''); }
function sourceName(src) { return src.kind === 'none' ? 'No source yet' : src.kind === 'device' || src.kind === 'loopback' ? deviceName(src.label).model || 'Windows default' : src.label || { tone: 'Test tone', noise: 'Pink noise', soundboard: 'Soundboard', player: 'Audio player', rest: 'Everything else' }[src.kind] || src.id; }

/* ---------- whoever hears them ---------- */
function listener(i, on) {
  const b = S.buses[i], p = `buses.${i}`, sub = h('span.sub'), [bar, val] = level('buses', i, b.name, on);
  const el = h('div.dst' + (i > 4 ? '.b' : '') + (b.mute ? '.off' : ''), { 'data-i': i, ...hover('buses', i) }, muteButton('buses', i, b.name, i > 4 ? i === 5 ? 'chat' : 'cast' : 'head', on), nameOf('buses', i, on), val, sub, bar); movable(el, 'buses', i);
  const tell = () => { const st = status.buses[i] || {}, d = get(p + '.device'); sub.textContent = !d ? 'No device yet' : SHORT[st.error] || st.error || (d.startsWith('mic:') ? get(p + '.deviceLabel') || 'Virtual microphone' : deviceName(get(p + '.deviceLabel')).model || 'Windows default'); sub.title = st.error || get(p + '.deviceLabel') || ''; sub.classList.toggle('bad', !!d && !!st.error); };
  for (const d of ['status', p + '.device', p + '.deviceLabel']) on(d, tell); return el;
}

/* ---------- moving things ---------- */
const beside = (kind, i) => kind === 'strips' ? S.strips.map((_, k) => k) : mixes().filter(k => k < 5 === i < 5);
function place(kind, i, by) {
  const l = beside(kind, i), at = l.indexOf(i), to = clamp(at + by, 0, l.length - 1); if (to === at) return;
  if (kind === 'strips') return send({ c: 'moveStrip', id: S.strips[i].id, by: to - at }); const all = mixes(true); send({ c: 'moveMix', i, by: all.indexOf(l[to]) - all.indexOf(i) });
}
/** Dragging a name up or down carries it along while its neighbours make room. */
function movable(el, kind, i) {
  el.addEventListener('pointerdown', e => {
    if (e.button || !e.target.closest('.name,.ic,.sub')) return; const group = beside(kind, i).map(k => elOf(kind, k)), from = group.indexOf(el), box = group.map(c => c.getBoundingClientRect()), step = box.length > 1 ? Math.abs(box[1].top - box[0].top) : 0; let to = from, live = false;
    const shift = (c, y) => c.style.translate = y ? `0 ${y}px` : '';
    const move = m => { const d = m.clientY - e.clientY; if (!live) { if (Math.abs(d) < 6 || !step) return; live = true; el.setPointerCapture(e.pointerId); document.body.classList.add('sorting'); el.classList.add('moving'); } to = clamp(from + Math.round(d / step), 0, group.length - 1); group.forEach((c, k) => shift(c, k === from ? d : k > from && k <= to ? -step : k < from && k >= to ? step : 0)); wake(); };
    const end = u => {
      removeEventListener('pointermove', move); removeEventListener('pointerup', end); removeEventListener('pointercancel', end); if (!live) return; const rest = () => { document.body.classList.remove('sorting'); el.classList.remove('moving'); group.forEach(c => shift(c, 0)); wake(); };
      const stop = c => { c.stopPropagation(); c.preventDefault(); }; addEventListener('click', stop, { capture: true, once: true }); setTimeout(() => removeEventListener('click', stop, true), 60);
      // It waits in its new place until the mixer has moved it, which redraws the list.
      if (u.type === 'pointerup' && to !== from) { shift(el, (to - from) * step); place(kind, i, to - from); setTimeout(rest, 700); } else rest();
    };
    addEventListener('pointermove', move); addEventListener('pointerup', end); addEventListener('pointercancel', end);
  });
}

/* ---------- adding, deleting, taking back ---------- */
const undos = [], forget = () => { undos.length = 0; };
/** Does it at once and offers the way back, in the message and with Ctrl and Z. */
function undoable(text, back) { const u = { back }; undos.push(u); if (undos.length > 30) undos.shift(); toast(text, false, ['Undo', () => undo(u)]); }
function undo(u = undos.at(-1)) { const k = undos.indexOf(u); if (k < 0) return; undos.splice(k, 1); u.back(); $('#toast').className = ''; }
function addInput() { if (S.strips.length >= 16) return toast('16 inputs is the maximum. Delete one first.', true); sourceDialog(-1); }
function removeInput(i) { const s = S.strips[i]; if (!s) return; if (page === 'channel') page = ''; closeCard(); send({ c: 'removeStrip', id: s.id }); undoable(`Deleted ${s.name}`, () => send({ c: 'restoreStrip' })); }
const link = (i, b, on) => set(`strips.${i}.sends.${b}`, on);
function cut(i, b) { const id = S.strips[i].id; link(i, b, false); undoable(`${S.strips[i].name} no longer goes to ${mixName(b)}`, () => { const k = S.strips.findIndex(s => s.id === id); if (k >= 0) link(k, b, true); }); }
/** Takes a mix off the screen: nothing plays into it any more, and it lets go of its device. */
function removeMix(b) {
  const p = `buses.${b}`, was = [get(p + '.device'), get(p + '.deviceLabel')], ids = S.strips.filter(s => s.sends[b]).map(s => s.id), name = mixName(b); closeCard(); if (S.settings.listen === b) listen(b);
  S.strips.forEach((s, i) => s.sends[b] && link(i, b, false)); set(p + '.device', ''); undoable(`Removed ${name}`, () => { set(p + '.deviceLabel', was[1]); set(p + '.device', was[0]); S.strips.forEach((s, i) => ids.includes(s.id) && link(i, b, true)); });
}
const listen = i => { set('settings.listen', S.settings.listen === i ? -1 : i); topbar(); };

/* ---------- the card: what you need often about one sound or one mix ---------- */
function openCard(kind, i) { const same = card && sel.kind === kind && sel.i === i; if (same) return closeCard(true); if (page) go(''); sel = { kind, i }; card = true; tap(); regroup(); renderCard(); const c = $('#card'); c.classList.remove('pop'); void c.offsetWidth; c.classList.add('pop'); c.scrollTop = 0; wake(); }
function closeCard(focus) { if (!card) return; card = false; regroup(); renderCard(); if (focus) elOf(sel.kind, sel.i)?.querySelector('.name').focus(); wake(); }
const tap = () => send({ c: 'tap', n: sel.kind === 'strips' ? sel.i : 100 + sel.i });

/* ---------- drawing it ---------- */
function renderFrom() {
  $('#from').replaceChildren(h('div.lane', {}, S.strips.map(sound), h('button.add', { onclick: addInput, disabled: S.strips.length >= 16, title: S.strips.length >= 16 ? '16 inputs is the maximum' : 'An app, a microphone, a device or a file player' }, icon('plus'), 'Add a sound')));
}
function renderTo() {
  toScope?.(); for (let k = bars.length; k--;) if (bars[k].kind === 'buses') bars.splice(k, 1); together = mixes().join();
  toScope = scope(on => $('#to').replaceChildren(...mixes().map(i => listener(i, on)), S.buses.some((_, i) => !shown(i)) ? h('button.add', { onclick: () => outputDialog(-1), title: 'Another place for you to listen, or a mix for others' }, icon('plus'), 'Add an output') : ''));
}
/** Connecting or cutting a stream can bring a mix onto the screen, or take it off. */
function regroup() { if (together !== mixes().join()) renderTo(); wake(); }
function topbar() {
  $('#sceneBtn').replaceChildren(h('span', {}, scene === 'Default' || scenes.includes(scene) ? scene : 'Scenes'), icon('down')); $('#replay').hidden = !S.settings.replay;
  $('#nav').replaceChildren(...['apps', 'sounds', 'settings'].map(k => h('button', { 'aria-pressed': String(page === k), onclick: () => go(k) }, PAGES[k][0])));
  const i = S.settings.listen, b = $('#listening'); b.hidden = i < 1; if (i > 0) { b.replaceChildren(icon('head'), `Hearing ${mixName(i)}`, icon('close')); b.title = 'Go back to your own mix'; b.onclick = () => listen(i); }
}
function render() {
  watchers.clear(); toScope = panelScope = null; bars.length = 0; const at = $('#from').scrollTop, now = document.activeElement, name = now?.classList.contains('name') && itemOf(now); if (name?.kind === 'strips') name.i = S.strips.findIndex(s => s.id === now.closest('.src').dataset.id); if (sel.kind === 'strips' && sel.i >= S.strips.length) { sel = S.strips.length ? { kind: 'strips', i: S.strips.length - 1 } : { kind: 'buses', i: 0 }; card = false; }
  document.body.classList.remove('sorting'); topbar(); renderFrom(); renderTo(); $('#from').scrollTop = at; if (name) elOf(name.kind, name.i)?.querySelector('.name').focus({ preventScroll: true }); renderPage(); renderCard(); tap(); wake();
}
