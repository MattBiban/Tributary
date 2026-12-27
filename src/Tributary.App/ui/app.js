'use strict';
/* Header buttons, keyboard, and start-up. Loaded last. */
$('#sceneMenu').addEventListener('beforetoggle', e => { if (e.newState === 'open' && S) sceneMenu(); });
$('#home').onclick = () => { closeCard(); if (page) go(''); };
$('#rec').onclick = () => send({ c: 'record' });
$('#replay').onclick = () => send({ c: 'replaySave' });
/** Moves between the names on the mixer: up and down in a column, left and right between the two. */
function step(key) {
  const names = c => [...document.querySelectorAll(c + ' .name')], now = document.activeElement, from = names('.src'), to = names('.dst'), here = from.includes(now) ? from : to.includes(now) ? to : null; if (!here) return (from[0] || to[0])?.focus();
  if (key === 'ArrowLeft' || key === 'ArrowRight') { const other = key === 'ArrowLeft' ? from : to; if (other === here || !other.length) return; const y = now.getBoundingClientRect().top; return other.reduce((a, b) => Math.abs(b.getBoundingClientRect().top - y) < Math.abs(a.getBoundingClientRect().top - y) ? b : a).focus(); }
  here[clamp(here.indexOf(now) + (key === 'ArrowUp' ? -1 : 1), 0, here.length - 1)].focus();
}
/** Whichever was used last says which one a key is for: the pointer, or the keyboard's own focus. */
let keys = false; addEventListener('pointermove', () => { keys = false; }, { passive: true });
addEventListener('keydown', e => {
  if (!S || $('#dlg').open) return; const typing = e.target.closest?.('input,select,[popover]'), key = e.key.toLowerCase();
  if (e.key === 'Escape' && !$('#sceneMenu').matches(':popover-open')) { if (card) closeCard(true); else if (page) go(''); return; }
  if (e.ctrlKey && key === 'z' && undos.length && !typing) { e.preventDefault(); return undo(); }
  if (e.key === 'Tab') keys = true; if (typing || page) return; const own = itemOf(document.activeElement), at = (keys ? own || hot : hot || own) || (card ? sel : null), p = at && `${at.kind}.${at.i}`;
  if (e.ctrlKey && e.shiftKey && at && (e.key === 'ArrowUp' || e.key === 'ArrowDown')) { e.preventDefault(); keys = true; elOf(at.kind, at.i)?.querySelector('.name').focus({ preventScroll: true }); return place(at.kind, at.i, e.key === 'ArrowUp' ? -1 : 1); }
  if (e.ctrlKey || e.altKey || e.metaKey) return; if (e.key.startsWith('Arrow')) { e.preventDefault(); keys = true; return step(e.key); }
  if (!at) return; if (key === 'm') set(p + '.mute', !get(p + '.mute')); else if (key === 's' && at.kind === 'strips') set(p + '.solo', !get(p + '.solo')); else if (e.key === 'Delete' && at.kind === 'strips') removeInput(at.i); else return; e.preventDefault();
});
/** A click next to the card closes it. */
addEventListener('pointerdown', e => { if (card && !e.target.closest('#card,.src,.dst,#water,dialog,[popover],#toast')) closeCard(); });
connect(); requestAnimationFrame(frame);
