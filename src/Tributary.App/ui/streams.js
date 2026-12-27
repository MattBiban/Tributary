'use strict';
/* The sound itself, running from where it is made to whoever hears it. A stream is as thick as its volume, and the
   bright part inside it is what plays: loudness leaves the sound on the left and arrives on the right a moment later. */
const LONG = 256, STEPS = 48, past = new Map(), wide = new Map(), shine = new Map(), still = matchMedia('(prefers-reduced-motion:reduce)');
let head = 0, clock60 = 0, awake = 0, places = null, streams = [], over = null, pulling = null, tip = null, INK = {};
/** Draws again for a moment, after something changed. Without sound or change, nothing is drawn. */
const wake = () => awake = performance.now() + 900;
const smooth = t => t <= 0 ? 0 : t >= 1 ? 1 : t * t * t * (t * (t * 6 - 15) + 10);
const FULL = fade.to(0), thick = db => 3 + 24 * fade.to(db);
function ring(id) { let r = past.get(id); if (!r) past.set(id, r = { v: new Float32Array(LONG), now: 0, goal: 0 }); return r; }
/** Loudness on its way, t from 0 at the sound to 1 at the listener. */
function flow(r, t) { if (still.matches) return r.now; const f = head - t * 104 + LONG * 2, i = Math.floor(f), k = f - i; return r.v[i % LONG] * (1 - k) + r.v[(i + 1) % LONG] * k; }

/** Keeps the last seconds of every sound, always 60 values a second, however often the screen is drawn. */
function listenIn(dt, fresh) {
  if (fresh) S.strips.forEach((s, i) => { const v = M.s[i], r = ring(s.id); r.goal = !v || s.mute ? 0 : clamp(fade.to(Math.max(v[0], v[1]) - s.gain) / FULL, 0, 1); });
  let loud = false; clock60 += dt * 60; const n = Math.min(12, Math.floor(clock60)); clock60 -= Math.floor(clock60);
  for (const s of S.strips) { const r = ring(s.id); for (let k = 1; k <= n; k++) { r.now += (r.goal - r.now) * (r.goal > r.now ? .3 : .13); r.v[(head + k) % LONG] = r.now; } loud ||= r.now > .004; }
  head = (head + n) % LONG; if (loud) awake = Math.max(awake, performance.now() + 2200); if (past.size > S.strips.length + 8) for (const id of past.keys()) if (!S.strips.some(s => s.id === id)) past.delete(id);
}
/** up and down say which part of the band to fill: 1 and 1 is all of it, measured in half widths from its middle. */
function ribbon(g, q, half, rgb, alpha, from, up = 1, down = 1) {
  const { x0, x1, a, b } = q, X = t => x0 + (x1 - x0) * t, Y = t => a + (b - a) * smooth(t); g.beginPath(); for (let k = 0; k <= STEPS; k++) g.lineTo(X(k / STEPS), Y(k / STEPS) - up * half(k / STEPS)); for (let k = STEPS; k >= 0; k--) g.lineTo(X(k / STEPS), Y(k / STEPS) + down * half(k / STEPS));
  const c = g.createLinearGradient(x0, 0, x1, 0); c.addColorStop(0, `rgba(${from},0)`); c.addColorStop(.035, `rgba(${from},${alpha})`); c.addColorStop(.3, `rgba(${rgb},${alpha})`); c.addColorStop(1, `rgba(${rgb},${alpha})`); g.fillStyle = c; g.fill();
}
function drawStreams(dt, fresh) {
  listenIn(dt, fresh); const cv = $('#water'), box = $('#stage'); if (page || !box.clientWidth) return; const now = performance.now(); if (now > awake || !fresh && !document.hasFocus() && !pulling) return;
  const base = box.getBoundingClientRect(), list = mixes(), rows = S.strips.map((_, i) => elOf('strips', i)), outs = list.map(i => elOf('buses', i)); if (rows.includes(null) || outs.includes(null)) return;
  const ys = rows.map(e => { const r = e.getBoundingClientRect(); return r.top - base.top + r.height / 2; }), H = base.height, x0 = (rows[0]?.getBoundingClientRect().right ?? base.left + 260) - base.left + 18, x1 = (outs[0]?.getBoundingClientRect().left ?? base.right - 220) - base.left - 26, [g] = fit(cv), calm = 1 - Math.exp(-dt * 11);

  // How wide each stream is right now. A new one swells up and a cut one runs dry.
  const width = (i, b) => { const s = S.strips[i], k = s.id + b, goal = s.sends[b] ? thick(clamp(s.gain + s.sendGain[b], -60, 12)) : 0, w = wide.get(k) ?? goal, v = Math.abs(goal - w) < .05 ? goal : w + (goal - w) * calm; wide.set(k, v); return v; };
  const W = list.map(b => S.strips.map((_, i) => width(i, b))), total = W.map(l => l.reduce((a, w) => a + w + (w > .3 ? 1 : 0), 0)), more = $('#to .add'), room = H - (more ? 52 : 16), k = Math.min(1, (room - list.length * 14) / total.reduce((a, v) => a + Math.max(v, 70), 0)), size = total.map(v => Math.max(v * k, Math.min(70, room / list.length - 8))), gap = Math.max(6, (room - size.reduce((a, v) => a + v, 0)) / (list.length + 1));
  let y = gap; const want = {}; size.forEach((v, n) => { want[list[n]] = y + v / 2; y += v + gap; }); places ||= want; for (const b of list) places[b] = b in places ? places[b] + (want[b] - places[b]) * calm : want[b]; for (const b in places) if (!(b in want)) delete places[b];
  outs.forEach((e, n) => { e.style.transform = `translateY(${places[list[n]].toFixed(1)}px) translateY(-50%)`; }); if (more) { const n = list.length - 1; more.style.transform = `translateY(${Math.min(H - 46, places[list[n]] + size[n] / 2 + 26).toFixed(1)}px)`; }
  if (list.some(b => Math.abs(want[b] - places[b]) > .3)) wake();

  const light = (k, goal) => { const l = shine.get(k) ?? goal, v = still.matches || Math.abs(goal - l) < .01 ? goal : l + (goal - l) * calm; shine.set(k, v); return v; };
  streams = []; list.forEach((b, n) => { let y = places[b] - total[n] * k / 2; S.strips.forEach((s, i) => { const w = W[n][i] * k; if (w < .3) return; streams.push({ i, b, x0, x1, a: ys[i], b1: y + w / 2, w }); y += w + k; }); });
  const mark = pulling ? { kind: 'strips', i: pulling.i } : over ? null : hot || (card ? sel : null), lit = q => over ? q.i === over.i && q.b === over.b : !mark || (mark.kind === 'strips' ? q.i === mark.i : q.b === mark.i), solo = S.strips.some(s => s.solo); streams.sort((p, q) => lit(p) - lit(q));
  for (const q of streams) {
    const s = S.strips[q.i], st = status.strips[q.i], held = st?.blocked >> q.b & 1, dry = s.mute || S.buses[q.b].mute || held || solo && !s.solo && q.b < 5, nobody = !reaches(q.b), rgb = dry ? INK.off : q.b > 4 ? INK.orange : INK.pink, f = light(s.id + q.b, lit(q) ? 1 : .2), r = ring(s.id), line = { x0: q.x0, x1: q.x1, a: q.a, b: q.b1 };
    ribbon(g, line, () => q.w / 2, rgb, (dry ? .12 : .15) * f, dry ? INK.off : INK.foam); if (!dry && !nobody) ribbon(g, line, t => q.w / 2 * flow(r, t), rgb, (q.b > 4 ? .66 : .82) * f, INK.foam);
    // Light from above, as on the rest of the metal. It lies inside the band and only where sound passes.
    if (!dry && !nobody && q.w > 5) ribbon(g, line, t => q.w / 2 * flow(r, t), '255,255,255', .17 * f, '255,255,255', .78, -.22);
  }
  // The mouth of a mix: every stream that reaches it, taken together.
  list.forEach((b, n) => { const v = total[n] * k; if (v < 2) return; const live = M?.b[b] ? clamp(fade.to(Math.max(M.b[b][0], M.b[b][1])) / FULL, 0, 1) : 0; g.fillStyle = `rgba(${S.buses[b].mute || !reaches(b) ? INK.off : b > 4 ? INK.orange : INK.pink},${S.buses[b].mute ? .5 : .5 + .5 * live})`; g.beginPath(); g.roundRect(x1 + 5, places[b] - v / 2, 4, v, 2); g.fill(); });
  if (pulling) { const w = thick(S.strips[pulling.i].gain) / 2; ribbon(g, { x0, x1: pulling.x - base.left, a: ys[pulling.i], b: pulling.y - base.top }, () => w, pulling.to == null ? INK.foam : pulling.to > 4 ? INK.orange : INK.pink, .8, INK.foam); }
  if (over && !streams.some(q => q.i === over.i && q.b === over.b)) point(null);
}

/* ---------- connecting and cutting ---------- */
/** Pulls a new stream out of a sound. It connects to the mix it is let go near. */
function pull(i, e) {
  e.preventDefault(); point(null); pulling = { i, x: e.clientX, y: e.clientY, to: null }; document.body.classList.add('pulling'); const box = $('#stage').getBoundingClientRect();
  const move = m => { pulling.x = m.clientX; pulling.y = m.clientY; const y = m.clientY - box.top; pulling.to = m.clientX - box.left < box.width * .5 ? null : mixes().reduce((a, b) => a == null || Math.abs(places[b] - y) < Math.abs(places[a] - y) ? b : a, null); document.querySelectorAll('.dst').forEach(d => d.classList.toggle('drop', +d.dataset.i === pulling.to)); wake(); };
  const end = u => { for (const [n, f] of [['pointermove', move], ['pointerup', end], ['pointercancel', end], ['keydown', key]]) removeEventListener(n, f, true); const to = u?.type === 'pointerup' ? pulling.to : null; pulling = null; document.body.classList.remove('pulling'); document.querySelectorAll('.drop').forEach(d => d.classList.remove('drop')); if (to != null && !S.strips[i].sends[to]) link(i, to, true); wake(); }, key = k => { if (k.key === 'Escape') { k.stopPropagation(); end(); } };
  addEventListener('pointermove', move, true); addEventListener('pointerup', end, true); addEventListener('pointercancel', end, true); addEventListener('keydown', key, true);
}
/** Points out one stream and says what can be done with it. */
function point(q, e) {
  over = q; $('#water').style.cursor = q ? 'pointer' : ''; if (!q) { tip?.remove(); tip = null; return; } wake(); if (!e) return;
  tip ||= document.body.appendChild(h('div.tip', { role: 'tooltip' })); tip.replaceChildren(h('b', {}, `${S.strips[q.i].name} to ${mixName(q.b)}`), h('span', {}, `${fade.fmt(S.strips[q.i].sendGain[q.b])}. Scroll to change, click to cut`)); const r = tip.getBoundingClientRect(); tip.style.translate = `${Math.min(e.clientX + 16, innerWidth - r.width - 8)}px ${Math.min(e.clientY + 18, innerHeight - r.height - 8)}px`;
}
const under = e => { const r = $('#stage').getBoundingClientRect(), x = e.clientX - r.left, y = e.clientY - r.top; let best = null, d = 1e9; for (const q of streams) { const t = (x - q.x0) / (q.x1 - q.x0); if (t < .1 || t > 1) continue; const off = Math.abs(q.a + (q.b1 - q.a) * smooth(t) - y); if (off < Math.max(5, q.w / 2 + 2) && off < d) { d = off; best = q; } } return best; };
$('#water').addEventListener('pointermove', e => { if (!pulling) point(under(e), e); });
$('#water').addEventListener('pointerleave', () => point(null));
$('#water').addEventListener('click', e => { const q = under(e); if (card) return closeCard(); if (q) { point(null); cut(q.i, q.b); } });
$('#water').addEventListener('wheel', e => { const q = under(e); if (!q || e.ctrlKey) return; e.preventDefault(); set(`strips.${q.i}.sendGain.${q.b}`, clamp(S.strips[q.i].sendGain[q.b] - Math.sign(e.deltaY), -60, 12)); point(q, e); }, { passive: false });
