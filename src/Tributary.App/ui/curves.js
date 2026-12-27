'use strict';
/* The curves of the settings, in both views: the EQ, and the live gate and compressor. */
const C = {}; let FONT = 'sans-serif', views = [];
/** Reads the colours of the current look, so drawings always match the page. Each view adds its own in recolour(). */
function colours() { const s = getComputedStyle(document.documentElement); for (const n of ['well', 'line', 'grid', 'dim', 'text', 'pink', 'orange', 'off', 'desk', 'ink', 'raise', 'spec', 'area', 'areab', 'flat']) C[n] = s.getPropertyValue('--' + n).trim(); FONT = getComputedStyle(document.body).fontFamily; recolour(n => s.getPropertyValue('--' + n).trim()); }
function fit(cv) { const r = devicePixelRatio || 1, W = cv.clientWidth, H = cv.clientHeight, w = Math.round(W * r), t = Math.round(H * r); if (cv.width !== w || cv.height !== t) { cv.width = w; cv.height = t; } const g = cv.getContext('2d'); g.setTransform(r, 0, 0, r, 0, 0); g.clearRect(0, 0, W, H); return [g, W, H]; }

/* ---------- frequency response ---------- */
const fx = f => Math.log(f / 20) / Math.log(1000), xf = x => 20 * 1000 ** x, SPAN = 24;
const gy = (d, H) => H / 2 - d / SPAN * (H / 2 - 12);
/** bands() returns what to draw; points shows draggable handles; mark is a frequency to point out. */
function response(p, bands, opts = {}) { const cv = h('canvas.graph', { 'aria-label': opts.label }), v = { cv, p, sp: new Float32Array(96).fill(-120), draw: dt => drawResponse(v, bands(), opts, dt) }; views.push(v); return v; }
function drawResponse(v, { on, bands }, o, dt) {
  const [g, W, H] = fit(v.cv); g.lineWidth = 1; g.font = '11px ' + FONT; g.textAlign = 'left';
  for (const f of [50, 100, 200, 500, 1000, 2000, 5000, 10000]) { const x = Math.round(fx(f) * W) + .5, big = /^10*$/.test(String(f)); g.strokeStyle = big ? C.line : C.grid; g.beginPath(); g.moveTo(x, 0); g.lineTo(x, H); g.stroke(); if (big) { g.fillStyle = C.dim; g.fillText(f >= 1000 ? f / 1000 + ' kHz' : f + ' Hz', x + 5, H - 6); } }
  for (const d of [-12, 0, 12]) { const y = Math.round(gy(d, H)) + .5; g.strokeStyle = d ? C.grid : C.line; g.beginPath(); g.moveTo(0, y); g.lineTo(W, y); g.stroke(); g.fillStyle = C.dim; g.fillText(db(d).replace('.0 dB', ''), 5, y - 4); }
  if (M.sp) { g.beginPath(); g.moveTo(0, H); for (let i = 0; i < 96; i++) { v.sp[i] = Math.max(M.sp[i], v.sp[i] - 45 * dt); g.lineTo((i + .5) / 96 * W, H - clamp((v.sp[i] + 90) / 90, 0, 1) * H); } g.lineTo(W, H); g.fillStyle = C.spec; g.fill(); }
  if (o.plain) return; const other = sel.kind === 'buses' && sel.i > 4, hue = other ? C.orange : C.pink, ink = on ? hue : C.off, act = bands.filter(b => b.on); g.beginPath(); for (let x = 0; x <= W; x += 2) { const f = xf(x / W); let d = 0; for (const b of act) d += mag(b, f); const y = gy(clamp(d, -40, 30), H); x ? g.lineTo(x, y) : g.moveTo(x, y); }
  g.strokeStyle = ink; g.lineWidth = 2.5; g.stroke(); g.lineTo(W, gy(0, H)); g.lineTo(0, gy(0, H)); g.fillStyle = on ? other ? C.areab : C.area : C.flat; g.fill();
  if (o.points) bands.forEach((b, n) => { const [x, y] = o.at(n, W, H), live = b.on && on, cur = n === band; g.beginPath(); g.arc(x, y, cur ? 11 : 9, 0, 7); g.fillStyle = cur ? C.text : live ? hue : C.raise; g.fill(); if (!cur && !live) { g.strokeStyle = C.off; g.lineWidth = 1.5; g.stroke(); } g.fillStyle = cur ? C.desk : live ? C.ink : C.text; g.textAlign = 'center'; g.font = '600 12px ' + FONT; g.fillText(n + 1, x, y + 4); });
}
function mag(b, f) {
  const w = 2 * Math.PI * b.freq / 48000, c = Math.cos(w), al = Math.sin(w) / 2 / b.q, A = 10 ** (b.gain / 40), s = 2 * Math.sqrt(A) * al; let k;
  switch (b.type) {
    case 'lowShelf': k = [A * (A + 1 - (A - 1) * c + s), 2 * A * (A - 1 - (A + 1) * c), A * (A + 1 - (A - 1) * c - s), A + 1 + (A - 1) * c + s, -2 * (A - 1 + (A + 1) * c), A + 1 + (A - 1) * c - s]; break;
    case 'highShelf': k = [A * (A + 1 + (A - 1) * c + s), -2 * A * (A - 1 + (A + 1) * c), A * (A + 1 + (A - 1) * c - s), A + 1 - (A - 1) * c + s, 2 * (A - 1 - (A + 1) * c), A + 1 - (A - 1) * c - s]; break;
    case 'lowPass': k = [(1 - c) / 2, 1 - c, (1 - c) / 2, 1 + al, -2 * c, 1 - al]; break; case 'highPass': k = [(1 + c) / 2, -1 - c, (1 + c) / 2, 1 + al, -2 * c, 1 - al]; break;
    case 'notch': k = [1, -2 * c, 1, 1 + al, -2 * c, 1 - al]; break; default: k = [1 + al * A, -2 * c, 1 - al * A, 1 + al / A, -2 * c, 1 - al / A];
  }
  const o = 2 * Math.PI * f / 48000, m = (a, b, c) => (a + b * Math.cos(o) + c * Math.cos(2 * o)) ** 2 + (b * Math.sin(o) + c * Math.sin(2 * o)) ** 2; return 10 * Math.log10(m(k[0], k[1], k[2]) / m(k[3], k[4], k[5]) + 1e-12);
}

/* ---------- level in, level out ---------- */
/** Transfer curve with the live signal on it, and the last seconds of gain reduction beside it. */
function dynamics({ label, curve, threshold, isOn, level, reduction }) {
  const cv = h('canvas.graph', { 'aria-label': label }), hist = new Float32Array(240), v = { cv, at: 0, dot: -120, draw(dt, fresh) {
    const [g, W, H] = fit(cv), on = isOn(), side = Math.min(H, W * .5), sq = d => clamp((d + 72) / 72, 0, 1); g.font = '11px ' + FONT;
    if (curve) for (const d of [-60, -48, -36, -24, -12]) { const p = Math.round(sq(d) * side) + .5; g.strokeStyle = C.grid; g.lineWidth = 1; g.beginPath(); g.moveTo(p, 0); g.lineTo(p, H); g.moveTo(0, H - sq(d) * H); g.lineTo(side, H - sq(d) * H); g.stroke(); }
    if (curve) {
      const t = threshold(), x = sq(t) * side; g.setLineDash([3, 4]); g.strokeStyle = C.dim; g.beginPath(); g.moveTo(x, 0); g.lineTo(x, H); g.moveTo(0, H); g.lineTo(side, 0); g.stroke(); g.setLineDash([]); g.fillStyle = C.dim; g.textAlign = x > side - 70 ? 'right' : 'left'; g.fillText(db(t).replace('.0', ''), x + (x > side - 70 ? -6 : 6), 15);
      g.beginPath(); for (let d = -72; d <= 0; d += .75) { const X = sq(d) * side, Y = H - sq(curve(d)) * H; d > -72 ? g.lineTo(X, Y) : g.moveTo(X, Y); } g.strokeStyle = on ? C.pink : C.off; g.lineWidth = 2.5; g.stroke();
      v.dot = Math.max(fresh ? level() : -120, v.dot - 40 * dt); if (on && v.dot > -71) { g.beginPath(); g.arc(sq(v.dot) * side, H - sq(clamp(curve(Math.min(0, v.dot)), -72, 0)) * H, 7, 0, 7); g.fillStyle = C.text; g.fill(); }
    }
    const x0 = curve ? side + 18 : 34, w = W - x0, dy = d => 22 + -d / 24 * (H - 34); if (fresh) { hist[v.at] = on ? reduction() : 0; v.at = (v.at + 1) % 240; } if (w < 60) return;
    g.textAlign = 'left'; for (const d of [0, -6, -12, -18, -24]) { const y = Math.round(dy(d)) + .5; g.strokeStyle = d ? C.grid : C.line; g.lineWidth = 1; g.beginPath(); g.moveTo(x0, y); g.lineTo(W, y); g.stroke(); if (d && d > -24) { g.fillStyle = C.dim; g.fillText(db(d).replace('.0 dB', ''), x0 + 4, y - 3); } }
    g.beginPath(); g.moveTo(x0, dy(0)); for (let i = 0; i < 240; i++) g.lineTo(x0 + i / 239 * w, dy(clamp(hist[(v.at + i) % 240], -24, 0))); g.lineTo(W, dy(0)); g.fillStyle = C.spec; g.fill(); g.strokeStyle = C.dim; g.lineWidth = 1.5; g.stroke();
    const now = hist[(v.at + 239) % 240]; g.fillStyle = C.text; g.fillText(!on ? 'Off' : now < -.1 ? `Turning down ${Math.abs(now).toFixed(1)} dB` : 'Not turning anything down', x0 + 4, 14);
  } }; views.push(v); return cv;
}
