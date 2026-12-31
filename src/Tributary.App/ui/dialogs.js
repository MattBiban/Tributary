'use strict';
/* Choosing sources and devices, first-run setup, scenes. */
function dialog(...kids) { const d = $('#dlg'); d.replaceChildren(...kids.flat(Infinity).filter(Boolean)); if (!d.open) d.showModal(); d.scrollTop = 0; }
const closeDlg = () => { appsCb = null; $('#dlg').close(); };
$('#dlg').addEventListener('close', () => { appsCb = null; delete $('#dlg').dataset.setup; });
/** A press next to the box closes it. Its padding is still the box. */
$('#dlg').addEventListener('pointerdown', e => { const r = e.currentTarget.getBoundingClientRect(); if (e.target === e.currentTarget && S.settings.setupDone && (e.clientX < r.left || e.clientX > r.right || e.clientY < r.top || e.clientY > r.bottom)) closeDlg(); });
const OTHER_VIRTUAL = /voicemeeter|vb-audio|\bcable\b/i, foreign = d => !d.own && OTHER_VIRTUAL.test(d.name), byName = (a, b) => b.isDefault - a.isDefault || deviceName(a.name).model.localeCompare(deviceName(b.name).model);
/** Tributary's own device in Windows: "in" is its speakers, "B1" to "B3" are its microphones. */
const own = key => devices.find(d => d.own === key), plugged = () => status.virtual.phase === 'ready' && !!own('in');

/** One searchable list. groups: [title, icon, [{ id, title, sub, on, pick }], note?] */
function chooser(title, intro, groups) {
  const box = h('div.list'), q = h('input', { type: 'search', placeholder: 'Find a device or app', 'aria-label': 'Find a device or app' });
  const fill = () => { const w = q.value.trim().toLowerCase(); const out = groups().map(([t, ic, items, note, fold]) => { const hit = items.filter(x => !w || (x.title + ' ' + x.sub).toLowerCase().includes(w)); if (w && !hit.length || !items.length && !note) return null; const body = [hit.map(x => h('button.opt' + (x.on ? '.on' : ''), { onclick: x.pick }, icon(ic), h('span', {}, x.title), x.sub && h('small', {}, x.sub), x.on && icon('check'))), note && !w && h('p.dim', {}, note)]; return fold && !w ? h('details', {}, h('summary', {}, `${t} (${hit.length})`), body) : h('section', {}, h('h3', {}, t), body); }).filter(Boolean); box.replaceChildren(...(out.length ? out : [h('p.dim', {}, `Nothing matches “${q.value}”.`)])); };
  q.oninput = fill; q.onkeydown = e => { if (e.key === 'Enter') { e.preventDefault(); box.querySelector('.opt')?.click(); } if (e.key === 'ArrowDown') { e.preventDefault(); box.querySelector('.opt')?.focus(); } };
  box.onkeydown = e => { const d = { ArrowDown: 1, ArrowUp: -1 }[e.key]; if (!d) return; e.preventDefault(); const all = [...box.querySelectorAll('.opt')].filter(x => x.offsetParent); all[clamp(all.indexOf(document.activeElement) + d, 0, all.length - 1)]?.focus(); };
  fill(); dialog(h('header', {}, h('h2', {}, title), h('button.quiet', { onclick: closeDlg, 'aria-label': 'Close' }, icon('close'))), intro && h('p.dim', {}, intro), q, box); q.focus(); return fill;
}
/** A fitting icon for a new input. */
const iconFor = (kind, id) => kind === 'device' || kind === 'dualSense' ? 0 : kind === 'soundboard' ? 5 : kind === 'player' || /spotify|music|tidal|deezer|vlc/i.test(id) ? 3 : /discord|teams|zoom|skype|slack|whatsapp|telegram/i.test(id) ? 4 : /chrome|brave|firefox|edge|opera|vivaldi/i.test(id) ? 6 : kind === 'app' ? 2 : 1;
/** Others hear a microphone and you don't, everything else starts with you. */
const asMic = add => { const p = `strips.${S.strips.length}.sends.`; return { c: 'batch', cmds: [add, { c: 'set', path: p + 0, value: false }, { c: 'set', path: p + 5, value: true }] }; };
/** Chooses where an input gets its sound. With -1 it makes a new one, once something is chosen. */
function sourceDialog(i) {
  const cur = S.strips[i]?.source || {}, use = (kind, id, label) => () => {
    if (i < 0) {
      const mic = kind === 'device' || kind === 'dualSense', add = { c: 'addStrip', kind, id, label, color: iconFor(kind, id), name: mic ? 'Mic' : kind === 'loopback' ? deviceName(label).model : label || 'Input' }; send(mic ? asMic(add) : add); return closeDlg();
    } send({ c: 'batch', cmds: [['kind', 'none'], ['id', id], ['label', label], ['kind', kind]].map(([k, v]) => ({ c: 'set', path: `strips.${i}.source.${k}`, value: v })) }); closeDlg(); };
  const it = (kind, id, title, sub, label = title) => ({ title, sub, on: cur.kind === kind && (cur.id === id || !id), pick: use(kind, id, label) }), dev = kind => d => { const n = deviceName(d.name); return it(kind, d.id, n.model, d.isDefault ? 'Windows default' : n.kind, d.name); }; let list = null;
  // Only one input can have everything else, so choosing it here takes it from the other one.
  const all = S.strips.findIndex((s, k) => k !== i && s.source.kind === 'rest'), rest = it('rest', '', 'Everything else', all < 0 ? 'Every app without its own input' : S.strips[all].name === 'Everything else' ? 'Moves here from its present input' : `Moves here from ${S.strips[all].name}`), take = rest.pick; rest.pick = () => { if (all >= 0) set(`strips.${all}.source.kind`, 'none'); take(); };
  const ins = devices.filter(d => d.isInput && !d.own && !foreign(d)).sort(byName), outs = devices.filter(d => !d.isInput && !d.own && !foreign(d)).sort(byName), fill = chooser(i < 0 ? 'Add a sound' : `Where ${S.strips[i].name} comes from`, '', () => [
    ['Microphones', 'mic', [it('device', 'default', 'Windows default microphone', 'Follows Windows'), ...(S.settings.dualSense || cur.kind === 'dualSense' || devices.some(d => d.pad) ? [it('dualSense', '', 'DualSense microphone', 'Cable or Bluetooth')] : []), ...ins.map(dev('device'))]],
    ['Apps', 'screen', [rest, ...(list || []).map(a => it('app', a.id, a.name, a.active ? 'Playing now' : 'Open'))], !list ? 'Looking for apps…' : own('in')?.isDefault ? list.length ? null : 'Apps show up here once they play a sound.' : 'Apps also keep playing on their own device. To hear them only through the mixer, let Windows play into it under Settings.'],
    ['Everything playing on a device', 'speaker', outs.map(dev('loopback'))],
    ['Built in', 'pads', [it('soundboard', '', 'Soundboard', 'The pads under Sounds'), it('player', '', 'Audio player', 'Files from this PC'), it('tone', '', 'Test tone', '1 kHz'), it('noise', '', 'Pink noise', 'For checking levels'), ...(i < 0 ? [] : [it('none', '', 'Nothing', 'Leave this input empty')])]],
    ['Other virtual devices', 'plug', devices.filter(foreign).sort(byName).map(d => dev(d.isInput ? 'device' : 'loopback')(d)), null, true]]);
  appsCb = l => { list = l; if ($('#dlg').open) fill(); }; send({ c: 'apps' });
}
/** Chooses where a mix plays. With -1 it brings another mix onto the screen. */
function outputDialog(i) {
  if (i < 0) return addOutput();
  const cur = S.buses[i].device, use = (id, label) => () => { send({ c: 'batch', cmds: [{ c: 'set', path: `buses.${i}.deviceLabel`, value: label }, { c: 'set', path: `buses.${i}.device`, value: id }] }); closeDlg(); }, it = (id, title, sub, label = title) => ({ title, sub, on: cur === id, pick: use(id, label) }), dev = d => { const n = deviceName(d.name); return it(d.id, n.model, d.isDefault ? 'Windows default' : n.kind, d.name); };
  const up = status.virtual.phase === 'ready', mics = ['Microphone for other apps', 'mic', up ? ['B1', 'B2', 'B3'].filter(k => own(k)).map(k => it('mic:' + k, k === 'B1' ? 'Tributary' : `Tributary Mic ${k}`, 'Shows up as a microphone', own(k).name)) : [], !up ? 'Install Tributary’s devices under Settings, and other apps can use this mix as their microphone.' : i > 5 && !own(tags[i]) ? `For a microphone of its own, switch on the extra ones under Settings.` : 'Pick the same name as the microphone in Discord, OBS or your game.'];
  const real = ['Headphones and speakers', 'head', devices.filter(d => !d.isInput && !d.own && !foreign(d)).sort(byName).map(dev)], rest = ['Other virtual devices', 'plug', devices.filter(d => !d.isInput && foreign(d)).sort(byName).map(dev), null, true];
  chooser(`Where ${mixName(i)} goes`, '', () => [...(i > 4 ? [mics, real] : [real]), ...(i > 4 ? [] : [mics]), rest, ['No device', 'close', [it('', 'No device', 'Switch this mix off')]]]);
}
let picked = {};
/** First run. Stays open while the driver installs, then rebuilds itself with the answers kept. */
function setup(again) {
  if (!S || $('#dlg').open && again !== true) return; if (again !== true) picked = {}; const c = status.virtual, up = plugged(), l = i => devices.filter(d => d.isInput === i && !d.own).sort(byName), outs = l(false), ins = l(true), known = (list, id, last) => (list.find(d => d.id === id) || list.find(d => d.isDefault && !foreign(d)) || list.find(d => d.id === last))?.id || '', O = (list, none) => [['', none], ...list.map(d => [d.id, d.name + (d.isDefault ? ', Windows default' : '')])];
  const a = select(O(outs, 'Choose a device'), picked.a ?? known(outs, S.buses[0].device, S.settings.lastOutput), v => picked.a = v, 'Where you listen'), m = select(O(ins, 'No microphone'), picked.m ?? known(ins, S.strips.find(s => s.source.kind === 'device')?.source.id, S.settings.lastInput), v => picked.m = v, 'Microphone'); picked.all ??= true;
  $('#dlg').dataset.setup = 1; dialog(h('h2', {}, 'Set up your mixer'), h('div.field', {}, h('label', {}, 'Where do you listen?'), a), h('div.field', {}, h('label', {}, 'Your microphone'), m),
    up ? [check('Play every app through the mixer', { get: () => picked.all, set: v => picked.all = v, deps: [] }, 'Windows then plays into Tributary, and the sound arrives in the input Everything else. When Tributary is closed, Windows goes back to your own device by itself.'), h('p', {}, 'For calls and streams, choose “Microphone (Tributary)” in Discord, OBS or your game.')]
      : h('div.field', {}, h('label', {}, 'Tributary in Windows'), c.phase === 'busy' ? h('p.working', { role: 'status' }, c.message || 'Working…') : [h('p', {}, 'Adds one output, so every app can play into the mixer, and one microphone, so Discord, OBS and games can hear your mix.'), c.phase === 'error' && h('p.bad', { role: 'alert' }, icon('warn'), c.message), h('div.row', {}, h('button', { onclick: () => send({ c: 'virtualInstall' }) }, c.phase === 'error' ? 'Try again' : 'Install')), h('p.dim', {}, 'Windows asks for permission once and USB devices may disconnect for a moment. The driver has caused blue screens on some PCs, so save your work first.')]),
    h('div.acts', {}, h('button', { onclick: () => { set('settings.setupDone', true); closeDlg(); } }, 'Skip'), h('button.primary', { onclick: () => { send({ c: 'setup', listen: a.value, mic: m.value, everything: up && picked.all }); closeDlg(); } }, 'Start mixing')));
}
function sceneMenu() {
  const name = h('input', { placeholder: 'Name', maxlength: 60, 'aria-label': 'Scene name', value: scene === 'Default' ? '' : scene }), save = () => { const n = name.value.trim(); if (!n) return name.focus(); send({ c: 'sceneSave', name: n }); $('#sceneMenu').hidePopover(); toast(`Saved scene ${n}`); };
  name.onkeydown = e => { e.stopPropagation(); if (e.key === 'Enter') save(); };
  const load = (s, hint) => h('button.opt' + (s === scene ? '.on' : ''), { onclick: () => { send({ c: 'sceneLoad', name: s }); $('#sceneMenu').hidePopover(); toast(s === 'Default' ? 'Back to the default mix' : `Loaded scene ${s}`, false, ['Undo', () => send({ c: 'sceneUndo' })]); } }, h('span', {}, s), hint && h('small', {}, hint), s === scene && icon('check'));
  $('#sceneMenu').replaceChildren(h('div.scenes', {}, h('div', {}, load('Default', 'Reset, keep my devices')), scenes.map(s => h('div', {}, load(s), confirmButton('Delete', () => { send({ c: 'sceneDelete', name: s }); $('#sceneMenu').hidePopover(); }, '.quiet')))), !scenes.length && h('p.dim', {}, 'A scene remembers every level, route and effect. Save one for calls and one for streaming, then switch with a click or a shortcut.') || '', h('div.row', {}, name, h('button.primary', { onclick: save }, 'Save')));
}
function addOutput() {
  const free = (a, z) => mixes(true).filter(i => i >= a && i < z && !shown(i)), you = free(0, 5)[0], cmd = (b, v) => Object.entries(v).map(([k, value]) => ({ c: 'set', path: `buses.${b}.${k}`, value })), used = S.buses.map(b => b.device);
  // A second place to listen starts with everything the first one plays.
  const hear = d => { const n = deviceName(d.name); return { title: n.model, sub: n.kind, pick: () => { send({ c: 'batch', cmds: [...cmd(you, { name: n.kind || n.model, deviceLabel: d.name, device: d.id }), ...S.strips.map((s, k) => ({ c: 'set', path: `strips.${k}.sends.${you}`, value: s.sends[0] }))] }); closeDlg(); } }; };
  const others = b => { const mic = own(tags[b]); return { title: S.buses[b].name, sub: mic ? `Shows up as ${mic.name}` : 'To record, or for a device you choose later', pick: () => { if (mic) send({ c: 'batch', cmds: cmd(b, { deviceLabel: mic.name, device: 'mic:' + tags[b] }) }); closeDlg(); card = false; openCard('buses', b); } }; };
  chooser('Add an output', '', () => [['Another place for you to listen', 'head', you == null ? [] : devices.filter(d => !d.isInput && !d.own && !foreign(d) && !used.includes(d.id)).sort(byName).map(hear), you == null ? 'All five are in use.' : null], ['A mix for others', 'cast', free(5, 8).map(others), free(5, 8).length ? 'Drag sounds to it to choose what they hear.' : 'All three are in use.']]);
}
/* ---------- shortcuts ---------- */
let what = { on: 'strips.0', act: '', by: 3 }, unlisten = null, keyNames = null; navigator.keyboard?.getLayoutMap?.().then(m => { keyNames = m; }, () => { });
/** A shortcut in words. A key goes by what is printed on it. */
const nice = t => t.startsWith('key:') ? t.slice(4).split('+').map(k => { const n = keyNames?.get(k); return n ? n === 'ß' ? n : n.toUpperCase() : k.replace(/^(Key|Digit|Arrow)/, ''); }).join(' + ') : t.replace(/^cc:(\d+):(\d+)/, 'MIDI knob $2 (ch $1)').replace(/^note:(\d+):(\d+)/, 'MIDI note $2 (ch $1)');
/** Waits for a key or a MIDI control and makes it do what is chosen. Whoever draws the page again calls unlisten first, or it would still take the next key. */
function learnButton(label) {
  const idle = 'Press a key or MIDI control', btn = h('button.primary', {}, idle);
  btn.onclick = () => {
    if (unlisten) return unlisten(); btn.textContent = 'Listening. Esc cancels'; send({ c: 'learn', on: true });
    const end = t => { removeEventListener('keydown', key, true); learnCb = unlisten = null; send({ c: 'learn', on: false }); btn.textContent = idle; if (!t) return; const [a, target] = what.act.split('|'), action = a.replace(/[+-]$/, ''); if (action === 'value' && t.startsWith('key:')) return toast('That one needs a MIDI knob or fader. For keys, choose “Turn it up” or “Turn it down”.', true); send({ c: 'bindAdd', trigger: t, action, target, amount: action === 'step' ? what.by * (a.endsWith('-') ? -1 : 1) : 0, label: label() + (action === 'step' ? ` by ${what.by} dB` : '') }); };
    const key = e => { e.preventDefault(); e.stopPropagation(); if (e.key === 'Escape') return end(); if (['Control', 'Alt', 'Shift', 'Meta', 'AltGraph'].includes(e.key)) return; const gr = e.getModifierState('AltGraph'); /* Windows sees Alt Gr as both. */ end('key:' + (e.ctrlKey || gr ? 'Ctrl+' : '') + (e.altKey || gr ? 'Alt+' : '') + (e.shiftKey ? 'Shift+' : '') + e.code); };
    addEventListener('keydown', key, true); learnCb = end; unlisten = () => end();
  };
  return btn;
}
/** Updates. The button in the top bar is only there when there is something to install. */
function showUpdate() {
  const u = status.update, b = $('#update'); if (!u) return; const t = { found: 'Update', loading: `Downloading ${u.percent}%`, installing: 'Installing' }[u.phase]; b.hidden = !t; if (t && b.textContent !== t) b.textContent = t; b.title = `Tributary ${u.version}`; b.onclick = updateDialog;
  if (u.message && u.phase === 'found' && u.message !== showUpdate.said) toast(u.message, true); showUpdate.said = u.message;
}
function updateDialog() {
  const u = status.update; if (u.phase !== 'found') return; const news = h('button', { onclick: () => send({ c: 'open', what: 'release' }) }, u.ready ? 'What’s new' : 'Open its page');
  dialog(h('header', {}, h('h2', {}, `Tributary ${u.version} is out`), h('button.quiet', { onclick: closeDlg, 'aria-label': 'Close' }, icon('close'))), h('p', {}, `You have ${u.current}. ` + (u.ready ? 'Your mixes and settings stay as they are. Sound stops for a few seconds while Tributary closes and comes back.' : 'This copy didn’t come from the setup file, so get the new one from its page.')), u.message && h('p', {}, u.message),
    h('div.acts', {}, news, h('button', { onclick: closeDlg }, 'Later'), u.ready && h('button.primary', { onclick: () => { closeDlg(); send({ c: 'updateInstall' }); } }, 'Update now')));
}
/** The part of the settings about updates. */
function updateBox() {
  const line = h('p'), acts = h('div.row'); let last;
  pw('status', () => {
    const u = status.update, key = JSON.stringify(u); if (!u || key === last) return; last = key;
    line.textContent = { checking: 'Looking for a newer version…', latest: `Tributary ${u.current} is the newest version.`, found: `Tributary ${u.version} is out. You have ${u.current}. ${u.message}`, loading: `Downloading Tributary ${u.version}, ${u.percent}%`, installing: 'Installing. Tributary closes and comes back in a moment.', failed: u.message }[u.phase] || `This is Tributary ${u.current}.`;
    acts.replaceChildren(u.phase === 'found' ? h('button.primary', { onclick: updateDialog }, 'Update') : h('button', { disabled: ['checking', 'loading', 'installing'].includes(u.phase), onclick: () => send({ c: 'updateCheck' }) }, 'Look for an update'));
  });
  return [h('h2', {}, 'Updates'), line, acts, check('Look every day', 'settings.updates', 'After every start and then once a day, this asks GitHub, where Tributary comes from. Nothing about you or this PC is sent.')];
}
/** The switch for a DualSense over Bluetooth, for the settings of both views. */
function padBox() {
  const line = h('p'), acts = h('div.row'); let last;
  const on = { get: () => S.settings.dualSense, set: v => { if (!v || status.dualSense.installed) return send({ c: 'dualSense', on: v }); fire('settings.dualSense'); padDialog(); }, deps: ['settings.dualSense'] };
  pw('status', () => {
    const d = status.dualSense, key = JSON.stringify(d) + S.settings.dualSense; if (!d || key === last) return; last = key; const off = !S.settings.dualSense && d.phase !== 'busy';
    line.textContent = off ? '' : { busy: d.message, restart: 'Restart Windows to finish. Save your work first.', error: d.message }[d.phase] || (d.here ? d.message || 'Your controller is connected.' : 'Press the PS button to connect your controller.');
    line.className = !off && d.phase === 'error' ? 'bad' : ''; line.hidden = !line.textContent; acts.replaceChildren(!off && !d.phase && d.taken ? h('button', { onclick: () => send({ c: 'dualSenseReconnect' }) }, 'Reconnect') : !off && d.phase === 'error' ? h('button', { onclick: d.installed ? () => send({ c: 'dualSense', on: true }) : padDialog }, 'Try again') : ''); acts.hidden = !acts.firstElementChild;
  });
  const row = check('Wireless DualSense', on, 'Its microphone then works over Bluetooth too, also while you play. Games see a wired controller in its place.'); row.lastElementChild.append(line, acts); return row;
}
function padDialog() {
  dialog(h('header', {}, h('h2', {}, 'Set up the wireless DualSense'), h('button.quiet', { onclick: closeDlg, 'aria-label': 'Close' }, icon('close'))),
    h('p', {}, 'This installs HidHide, a free driver that hides the controller from games while Tributary passes its buttons on. It is an 8 MB download. Windows asks for permission, and has to restart afterwards.'),
    h('p', {}, 'Some anti-cheat software may refuse to start a game while this is on. If a game complains, switch it off here and close Tributary, or uninstall HidHide.'),
    h('div.acts', {}, h('button', { onclick: closeDlg }, 'Not now'), h('button.primary', { onclick: () => { closeDlg(); send({ c: 'dualSense', on: true, install: true }); } }, 'Install')));
}
const CLEANERS = { best: ['Best', 'Knows a voice from everything else, such as keyboards, traffic and barking dogs. Holds this input back by about 70 ms.'], quick: ['Quick', 'Also knows a voice, but has less time to listen, so a bit more noise stays. About 30 ms.'], light: ['Light', 'Only takes out steady noise such as fans and hiss. For music and games, or an older PC. 11 ms.'] };
const cleaner = p => `${CLEANERS[get(p + '.denoise.kind')]?.[0]}, ${pct(get(p + '.denoise.amount'))}`;
const tooSlow = p => { const n = [get(p + '.enhance.on') && 'Enhance voice', get(p + '.denoise.on') && 'noise removal'].filter(Boolean).join(' and '); return `This PC can’t keep up with this one, so Light does the work. Switch ${n} off and on to try again.`; };
/** The step that makes a microphone sound like one in a studio. Only for inputs that carry a voice. */
const enhancer = p => isMic(get(p)) || get(p + '.enhance.on') ? { enhance: { t: 'Enhance voice', help: 'Takes out noise and echo, evens tone and level, softens sharp S sounds.', on: 'enhance.on', sum: () => pct(get(p + '.enhance.amount')), dep: ['enhance.amount'] } } : {};
function enhanceBox(p) {
  const i = +p.split('.')[1], hint = h('p.dim'), show = () => { const t = status.strips[i]?.slow ? tooSlow(p) : `${get(p + '.denoise.on') ? 'Noise removal says how much noise goes. ' : 'You don’t need noise removal as well. '}${get(p + '.denoise.kind') === 'best' ? 'Holds this input back by about 70 ms. For about 30 ms, choose Quick under Noise removal.' : 'Holds this input back by about 30 ms. For a cleaner voice, choose Best under Noise removal, at about 70 ms.'}`; if (hint.textContent !== t) hint.textContent = t; }; for (const d of ['status', p + '.denoise.kind', p + '.denoise.on', p + '.enhance.on']) pw(d, show);
  return [h('div', {}, param('Strength', p + '.enhance.amount', lin(0, 1, 1, pct)), hint)];
}
/** How the noise behind an input is taken out. */
function denoiseBox(p) {
  const q = p + '.denoise', i = +p.split('.')[1], hint = h('p.dim'), show = () => { const k = get(q + '.kind'), t = status.strips[i]?.slow ? tooSlow(p) : k === 'light' && get(p + '.enhance.on') ? 'Enhance voice has to know a voice, so Quick does the work while it is on. About 30 ms.' : CLEANERS[k]?.[1]; if (hint.textContent !== t) hint.textContent = t; }; for (const d of ['status', q + '.kind', q + '.on', p + '.enhance.on']) pw(d, show);
  const pick = h('div.seg', { role: 'group', 'aria-label': 'Kind of noise removal' }, Object.entries(CLEANERS).map(([k, [t]]) => { const b = h('button', { onclick: () => set(q + '.kind', k) }, t); pw(q + '.kind', () => b.setAttribute('aria-pressed', String(get(q + '.kind') === k))); return b; }));
  return [h('div.field', {}, h('label', {}, 'Kind'), pick, hint), h('div', {}, param('Strength', q + '.amount', lin(0, 1, .7, pct)), get(p + '.source.kind') === 'device' && check('Skip Windows’ own noise removal', q + '.raw', 'Takes the microphone as it is, so its sound isn’t cleaned twice. Not for Light.'))];
}
const DIRECT = 'Plays straight to the device, so nothing such as DTS changes the sound. Other apps can’t use the device by themselves meanwhile.';
/** What to say about a mix whose sound Windows still changes on its way out, or nothing. */
function effectsNote(i, where = '') {
  const st = status.buses[i] || {}, b = S.buses[i]; if (!st.ok || !b?.device || b.device.startsWith('mic:')) return '';
  if (!b.exclusive) return st.effects ? `Windows changes this sound on its way out, for example with DTS. Switch on Skip Windows’ effects${where} to hear it as it is.` : '';
  return st.direct ? '' : st.refused === '0x8889000A' ? 'Another app is holding this device, so Windows’ effects are still on. Tributary keeps trying for a few minutes.' : 'This device can’t be played directly, so Windows’ effects stay on.';
}
/** Chooses what an output runs at. Only a device that is played directly can be told; otherwise this shows what Windows chose. */
function rateBox(i) {
  const p = `buses.${i}`, kHz = r => `${r / 1000} kHz`, slot = h('div'), hint = h('p.dim'); let last;
  pw('status', () => {
    const st = status.buses[i] || {}, want = get(p + '.rate'), all = st.direct ? st.rates || [] : [], now = all.includes(want) ? want : st.rate, key = [st.direct, now, all].join(); if (key === last) return; last = key;
    slot.replaceChildren(all.length ? select(all.map(r => [r, kHz(r)]), now, v => set(p + '.rate', +v), 'Sample rate') : h('span', {}, st.rate ? `${kHz(st.rate)}, set by Windows` : 'No sound device yet'));
    hint.textContent = !st.rate ? '' : all.length ? 'The mixer works at 48 kHz, like most games. Change this only if the device sounds better with it.' : 'Switch on Skip Windows’ effects to choose it here.';
  });
  return h('div.field.rate', {}, h('label', {}, 'Sample rate'), slot, hint);
}
/** The controls of an output. How a sound device is played comes first, and the rest shares the last column. */
const outputBox = (i, rest) => { const d = get(`buses.${i}.device`); return d && !d.startsWith('mic:') ? [check('Skip Windows’ effects', `buses.${i}.exclusive`, DIRECT), rateBox(i), h('div', {}, rest)] : rest; };
