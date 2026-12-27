'use strict';
/* Header buttons, keyboard, and start-up. Loaded last. */
$('#sceneMenu').addEventListener('beforetoggle', e => { if (e.newState === 'open' && S) sceneMenu(); });
$('#rec').onclick = () => send({ c: 'record' });
$('#replay').onclick = () => S.settings.replay ? send({ c: 'replaySave' }) : (set('settings.replay', true), toast('Now keeping the last 60 seconds. Press this again to save them.'));
$('#dlg').addEventListener('close', () => { appsCb = null; delete $('#dlg').dataset.setup; });
$('#dlg').addEventListener('pointerdown', e => { if (e.target === e.currentTarget && S.settings.setupDone) closeDlg(); });
addEventListener('keydown', e => {
  if (S && e.ctrlKey && e.key.toLowerCase() === 'z' && removed && !e.target.closest?.('input')) { e.preventDefault(); return undoRemove(); }
  if (S && e.ctrlKey && e.shiftKey && /^Arrow(Left|Right)$/.test(e.key) && !$('#dlg').open && !e.target.closest?.('input,select')) { e.preventDefault(); return place(sel.kind, sel.i, e.key === 'ArrowLeft' ? -1 : 1); }
  if (!S || e.ctrlKey || e.altKey || e.metaKey || $('#dlg').open || e.target.closest?.('input,select,[popover]')) return;
  const all = [...order().map(i => ['strips', i]), ...mixes().map(i => ['buses', i])], at = all.findIndex(([k, i]) => k === sel.kind && i === sel.i), key = e.key.toLowerCase(), p = `${sel.kind}.${sel.i}`;
  const go = k => { const slim = S.buses.map((_, x) => idle(x)).join(); choose(...all[clamp(k, 0, all.length - 1)]); if (slim !== S.buses.map((_, x) => idle(x)).join()) renderBuses(); document.querySelector('.ch.sel')?.scrollIntoView({ block: 'nearest', inline: 'nearest' }); };
  if (e.key === 'ArrowLeft') go(at - 1); else if (e.key === 'ArrowRight') go(at + 1); else if (key === 'm') set(p + '.mute', !get(p + '.mute')); else if (key === 'f') fold(sel.kind, sel.i, !get(p + '.folded')); else if (key === 's' && sel.kind === 'strips') set(p + '.solo', !get(p + '.solo')); else if (e.key === 'Delete' && sel.kind === 'strips') removeInput(sel.i); else return; e.preventDefault();
});
connect(); requestAnimationFrame(frame);
