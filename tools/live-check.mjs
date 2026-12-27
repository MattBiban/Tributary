// Live round trip on real hardware: quiet tone -> output device -> loopback capture -> meter.
// Usage: node tools/live-check.mjs <base url> <token> "<output device name>"
const [, , base, token, want] = process.argv, H = { 'X-Token': token };
const cmd = async o => (await fetch(base + '/api/cmd', { method: 'POST', headers: H, body: JSON.stringify(o) })).json(), set = (path, value) => cmd({ c: 'set', path, value }), sleep = ms => new Promise(r => setTimeout(r, ms)), meters = async () => (await fetch(base + '/api/meters', { headers: H })).json();
const dev = (await cmd({ c: 'devices' })).devices, out = dev.find(d => !d.isInput && d.name.includes(want)); if (!out) { console.log('No such device', dev.map(d => d.name)); process.exit(1); }
for (let i = 0; i < 6; i++) for (let b = 0; b < 8; b++) await set(`strips.${i}.sends.${b}`, false);
await set('strips.3.source.kind', 'tone'); await set('strips.3.gain', -30); await set('strips.3.sends.0', true); await set('buses.0.device', out.id);
await set('strips.4.source.id', out.id); await set('strips.4.source.kind', 'loopback'); await set('strips.4.sends.0', true); await sleep(3500);
let st = await cmd({ c: 'status' }), a = await meters(); await sleep(15000); const m = await meters();
console.log('output', st.buses[0]); console.log('loopback', st.strips[4]); console.log('A1 dBFS', m.b[0].slice(0, 2), 'captured dBFS', m.s[4].slice(0, 2), 'dropouts first/after 15 s', a.xr, m.xr, 'load %', m.cpu);
console.log('feedback send blocked:', st.strips[4].blocked === 1); console.log('apps', (await cmd({ c: 'apps' })).apps.map(x => x.id + (x.active ? '*' : '')).join(', '));
const r1 = await fetch(base + '/api/state'), r2 = await fetch(base + '/..%2f..%2fProgram.cs'); console.log('no token ->', r1.status, ' traversal ->', r2.status);
await set('buses.0.device', ''); await set('strips.3.source.kind', 'none'); await set('strips.4.source.kind', 'none');
