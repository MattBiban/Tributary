// Checks Tributary's own speakers and microphones on the real Windows devices, in about 15 seconds.
// Usage: node tools/virtual-check.mjs http://localhost:47800 dev
// Nothing is audible: tones only go to the virtual device. It replaces the mix in that data folder, so never point it at real settings.
// Apps that play to Speakers (Tributary) meanwhile disturb the speaker line, not the microphones.
const [, , url = 'http://localhost:47800', token = 'dev'] = process.argv, H = { 'X-Token': token };
const cmd = o => fetch(url + '/api/cmd', { method: 'POST', headers: H, body: JSON.stringify(o) }).then(r => r.json()), get = p => fetch(url + p, { headers: H }).then(r => r.json());
const set = (path, value) => cmd({ c: 'set', path, value }), sleep = ms => new Promise(r => setTimeout(r, ms));
const { devices } = await cmd({ c: 'devices' }), end = (own, input) => devices.find(d => d.own === own && d.isInput === input), speakers = end('in', false), mics = ['B1', 'B2', 'B3'].filter(k => end(k, true));
if (!speakers || !mics.includes('B1')) { console.log(`MISSING: ${speakers ? 'Microphone' : 'Speakers'} (Tributary). Install it under Settings > Tributary in Windows.`); process.exit(1); }
for (const s of (await get('/api/state')).state.strips) await cmd({ c: 'removeStrip', id: s.id });
for (let b = 0; b < 8; b++) await set(`buses.${b}.device`, '');
const add = (name, kind, id = '') => cmd({ c: 'addStrip', name, kind, id, label: name }), level = b => -20 - 2.5 * b;
await add('Tone', 'tone'); await set('buses.1.device', speakers.id); const paths = [['Speakers: mix -> Windows -> input', 'loopback', speakers.id, 1]];
for (const k of mics) { const b = 4 + +k[1]; await set(`buses.${b}.device`, `mic:${k}`); paths.push([`Mic ${k}: mix -> recording app`, 'device', end(k, true).id, b]); }
for (const [n, kind, id] of paths) await add(n, kind, id);
for (let s = 0; s <= paths.length; s++) for (let b = 0; b < 8; b++) { await set(`strips.${s}.sends.${b}`, s === 0); if (s === 0) await set(`strips.0.sendGain.${b}`, -2.5 * b); }
// Streams take a moment to open: wait until every path is steady, at most 8 seconds.
const near = m => paths.every(([, , , b], i) => Math.abs(m.s[i + 1][0] - level(b)) < 1);
for (let i = 0, run = 0; i < 27 && run < 4; i++) { await sleep(300); run = near(await get('/api/meters')) ? run + 1 : 0; }
const x0 = (await get('/api/meters')).xr, lo = paths.map(() => 99), hi = paths.map(() => -999); let bad = 0;
for (let t = 0; t < 32; t++) { await sleep(250); const m = await get('/api/meters'); paths.forEach((_, i) => { const v = m.s[i + 1][0]; lo[i] = Math.min(lo[i], v); hi[i] = Math.max(hi[i], v); }); }
const x1 = (await get('/api/meters')).xr, st = await cmd({ c: 'status' });
paths.forEach(([n, , , b], i) => { const want = level(b), ok = Math.abs(lo[i] - want) < 1 && Math.abs(hi[i] - want) < 1; bad += !ok; console.log(ok ? 'ok  ' : 'FAIL', n.padEnd(36), `want ${want.toFixed(1)} dB, got ${lo[i]} to ${hi[i]}`, st.strips[i + 1].error || st.strips[i + 1].hint || ''); });
await set('strips.0.mute', true); await sleep(1200); await get('/api/meters'); await sleep(500);
const q = (await get('/api/meters')).s.slice(1).map(v => v[0]), silent = q.slice(1).every(v => v < -90); bad += !silent;
console.log(silent ? 'ok   microphones silent when muted' : 'FAIL not silent when muted: ' + q.join(' ')); console.log(`dropouts during the 8 s measurement: ${x1 - x0}`); console.log(bad ? `${bad} FAILED` : 'ALL PASSED'); process.exit(bad ? 1 : 0);
