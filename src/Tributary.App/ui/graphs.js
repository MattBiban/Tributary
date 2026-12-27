'use strict';
/* The clock that draws everything, the volume bars, and the line that shows the delay. */
function recolour(css) { for (const n of ['pink', 'orange', 'off', 'foam']) INK[n] = [1, 3, 5].map(k => parseInt(css(n).slice(k, k + 2), 16)).join(); wake(); }
colours();
let lastT = performance.now(), seen = null;

/** The bright part of every volume bar. White means the sound is louder than it can be. */
function drawBars(dt, t, fresh) {
  for (const b of bars) {
    const v = (b.kind === 'strips' ? M.s : M.b)[b.i]; if (!v) continue; const peak = Math.max(v[0], v[1]); b.show = Math.max(fresh ? peak : -120, b.show - 30 * dt); if (fresh && peak > -.1) b.clip = t;
    const l = fade.to(b.show).toFixed(3), hot = t - b.clip < 1200, others = b.kind === 'buses' ? b.i > 4 : toOthers(b.i); if (l !== b.l) b.el.style.setProperty('--l', b.l = l); if (hot !== b.hot) b.el.classList.toggle('clip', b.hot = hot); if (others !== b.others) b.el.classList.toggle('b', b.others = others);
  }
}

function frame(t) {
  requestAnimationFrame(frame); const dt = Math.min(.1, (t - lastT) / 1000); lastT = t; if (!M || !S || document.hidden) return; const fresh = M !== seen; seen = M;
  if (!page) drawBars(dt, t, fresh); drawStreams(dt, fresh);
  for (const v of views) if (v.cv.isConnected) v.draw(dt, fresh);
  if (!fresh) return; const r = $('#rec'), on = M.rec >= 0, clock = x => `${Math.floor(x / 60)}:${String(Math.floor(x % 60)).padStart(2, '0')}`, now = on ? 'Stop ' + clock(M.rec) : 'Record'; r.classList.toggle('on', on); if (r.lastChild.textContent !== now) r.lastChild.textContent = now;
  document.querySelectorAll('[data-pad]').forEach(e => e.classList.toggle('on', M.pads.includes(+e.dataset.pad))); document.querySelectorAll('[data-gr]').forEach(e => { const v = (sel.kind === 'strips' ? M.s : M.b)[sel.i]; e.style.width = v ? clamp(-v[+e.dataset.gr] / 24, 0, 1) * 100 + '%' : 0; });
  liveFields.forEach(f => f(clock)); if (t - (frame.h || 0) > 500) { frame.h = t; health();}
}
let liveFields = [];
/** The tooltip on the health line: which device sets the delay, and what each input adds to it. */
const delays = b => [$('#health').dataset.long, b && 'Delay until you hear an input: its own plus the output.', ...(b ? S.strips.map((s, i) => status.strips[i]?.latency && `${s.name}: ${status.strips[i].latency} + ${b.latency} ms${status.strips[i].gaps ? `, ${status.strips[i].gaps} dropouts` : ''}`) : [])].filter(Boolean).join('\n');
/** Shows the delay, quietly. Speaks up when something needs attention: no output, overload, or gaps in the last ten seconds. */
function health() {
  const now = performance.now(); if (health.xr != null && M.xr > health.xr) health.at = now; health.xr = M.xr; const b = status.buses.find(x => x.master), e = $('#health'), gaps = `${M.xr} dropout${M.xr === 1 ? '' : 's'}`, busy = M.cpu > 80, lost = M.drop > 0 || now - (health.at ?? -1e9) < 1e4;
  const t = !b ? 'No output device yet' : busy ? `Mixer overloaded, ${M.cpu.toFixed(0)}%` : lost ? gaps : `${b.latency} ms`; if (e.textContent !== t) e.textContent = t; e.dataset.long = b ? `${b.latency} ms delay, ${M.cpu.toFixed(0)}% busy, ${gaps} since it started` : 'No output device yet'; e.title = delays(b); e.classList.toggle('bad', !b || busy || lost);
}
