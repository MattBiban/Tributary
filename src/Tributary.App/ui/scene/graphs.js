'use strict';
/* The clock that draws everything, the level meters, and the line that shows the delay. */
function recolour(css) { for (const n of ['lowa', 'lowb']) C[n] = css(n); }
colours();
const CLIP = -.1; let lastT = performance.now(), seen = null;

function drawMeter(m, dt, t, fresh) {
  const v = (m.kind === 'strips' ? M.s : M.b)[m.i]; if (!v || !m.cv.clientHeight) return; const [g, W, H] = fit(m.cv), top = PAD, len = H - PAD * 2, y = d => top + len * (1 - fade.to(d)), bw = m.slim ? 3 : clamp(Math.floor((W - 26) / 2), 8, 13), gap = 2, muted = get(`${m.kind}.${m.i}.mute`), x0 = m.slim ? (W - bw * 2 - gap) / 2 : 4;
  const b = m.kind === 'buses' ? m.i > 4 : toOthers(m.i), low = b ? C.lowb : C.lowa, mid = b ? C.orange : C.pink;
  for (let c = 0; c < 2; c++) {
    m.show[c] = Math.max(fresh ? v[c] : -120, m.show[c] - 26 * dt); if (m.show[c] >= m.hold[c]) { m.hold[c] = m.show[c]; m.t[c] = t; } else if (t - m.t[c] > 1200) m.hold[c] -= 20 * dt;
    const x = x0 + c * (bw + gap), s = m.show[c]; g.fillStyle = C.line; g.fillRect(x, top - 1, bw, len + 2); g.fillStyle = C.well; g.fillRect(x + 1, top, bw - 2, len);
    for (const [a, b, k] of [[-60, -18, low], [-18, CLIP, mid], [CLIP, 12, C.text]]) if (s > a) { const e = Math.min(b, s); g.fillStyle = muted ? C.off : k; g.fillRect(x, y(e), bw, y(a) - y(e)); }
    if (m.hold[c] > -58) { g.fillStyle = m.hold[c] > CLIP ? C.text : muted ? C.off : mid; g.fillRect(x, y(m.hold[c]) - 1, bw, 2); }
  }
  // The clipping part of a bar is thin, so clipping also gets a mark above the meter.
  if (Math.max(...m.hold) > CLIP) { g.fillStyle = C.text; g.fillRect(x0, top - 10, bw * 2 + gap, 6); }
  if (m.slim) return; m.f.classList.toggle('sounding', !muted && Math.max(...m.hold) > -58);
  // How far compressor, ducking and limiter turn this channel down, from the top. The gate is left out: it sits closed whenever nobody speaks.
  const gr = m.kind === 'strips' ? v[3] + v[5] + v[6] : v[2] + v[3]; if (gr < -.2) { g.fillStyle = C.dim; g.fillRect(0, top, 2, Math.min(len, -gr / 40 * len)); }
  if (W > 34) { g.fillStyle = C.dim; g.font = '10px ' + FONT; g.textAlign = 'left'; for (const d of [12, 0, -12, -24, -40]) g.fillText(d > 0 ? '+' + d : String(Math.abs(d)), x0 + bw * 2 + gap + 5, y(d) + 3.5); }
}

function frame(t) {
  requestAnimationFrame(frame); const dt = Math.min(.1, (t - lastT) / 1000); lastT = t; if (!M || !S || document.hidden) return; const fresh = M !== seen; seen = M;
  for (const m of meters) drawMeter(m, dt, t, fresh);
  for (const v of views) if (v.cv.isConnected) v.draw(dt, fresh);
  if (!fresh) return; const r = $('#rec'), on = M.rec >= 0, clock = x => `${Math.floor(x / 60)}:${String(Math.floor(x % 60)).padStart(2, '0')}`, now = on ? 'Stop ' + clock(M.rec) : 'Record'; r.classList.toggle('on', on); if (r.lastChild.textContent !== now) r.lastChild.textContent = now;
  document.querySelectorAll('[data-pad]').forEach(e => e.classList.toggle('on', M.pads.includes(+e.dataset.pad))); document.querySelectorAll('[data-gr]').forEach(e => { const v = (sel.kind === 'strips' ? M.s : M.b)[sel.i]; e.style.width = v ? clamp(-v[+e.dataset.gr] / 24, 0, 1) * 100 + '%' : 0; });
  liveFields.forEach(f => f(clock)); if (t - (frame.h || 0) > 500) { frame.h = t; health(); for (const m of meters) if (m.loud) { const v = M.b[m.i]?.[5], s = !(v > -70) ? '−∞' : v.toFixed(1).replace('-', '−'); if (m.loud.textContent !== s) m.loud.textContent = s; } }
}
let liveFields = [];
/** The tooltip on the health line: which device sets the delay, and what each input adds to it. */
const delays = b => ['Output delay, how busy the mixer is, and gaps in the sound since it started.', b && 'Delay until you hear an input: its own plus the output.', ...(b ? S.strips.map((s, i) => status.strips[i]?.latency && `${s.name}: ${status.strips[i].latency} + ${b.latency} ms${status.strips[i].gaps ? `, ${status.strips[i].gaps} dropouts` : ''}`) : [])].filter(Boolean).join('\n');
/** Turns bold when something needs attention: overload, no output, or gaps in the last ten seconds. */
function health() { const now = performance.now(); if (health.xr != null && M.xr > health.xr) health.at = now; health.xr = M.xr; const b = status.buses.find(x => x.master), e = $('#health'); const t = b ? [`${b.latency} ms`, `${M.cpu.toFixed(0)}% load`, `${M.xr} dropout${M.xr === 1 ? '' : 's'}`] : ['No output device yet']; if (e.dataset.v !== t.join()) { e.dataset.v = t.join(); e.replaceChildren(...t.map(x => h('span', {}, x))); } e.title = delays(b); e.classList.toggle('bad', !b || M.cpu > 80 || M.drop > 0 || now - (health.at ?? -1e9) < 1e4); }
