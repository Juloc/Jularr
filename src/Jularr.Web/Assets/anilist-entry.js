// The AniList entry of a title saves itself (AutoSave.js). One change can move another field there: the last episode completes the entry and gives it an end. After a save the page's own parts are read again, so the fields, the
// key that takes the change back and the head say what is stored. While the person types on, nothing they see is replaced; the next save reads them.
import { askPage, swapIn } from './c/Swap.js';

const FORM = 'anilist-entry', PARTS = ['title-units', 'title-head'];
let going = 0;

const text = (form) => new URLSearchParams(new FormData(form)).toString();
const typing = (form) => { const at = document.activeElement; return form.contains(at) && at.matches('input:not([type=checkbox], [type=range]), textarea') ? at : null; };

async function read(form) {
  const before = text(form), field = typing(form), held = field?.value;
  let next;
  try { next = await askPage(location.href); } catch { return; }      // the page stays as it is
  if (going || !next || !form.isConnected) return;
  if (!next.getElementById(FORM) || text(form) !== before || (field && field.value !== held)) return;
  const caret = field?.selectionStart ?? null, end = field?.selectionEnd ?? null;
  swapIn(next, PARTS, form, null, false);
  const at = document.activeElement;
  if (caret !== null && at?.name === field.name) try { at.setSelectionRange(caret, end); } catch { /* a field without a caret */ }
}

document.addEventListener('base:saving', (event) => {
  const form = event.target;
  if (form.id !== FORM) return;
  going++;
  Promise.resolve(event.detail).finally(() => {
    going--;
    if (going) return;
    if (!form.querySelector('[data-autosave-failed]:not([hidden])')) { read(form); return; }
    for (const part of form.querySelectorAll('input[data-score=part]')) part.dispatchEvent(new Event('input', { bubbles: true }));      // the old values are back: the sliders follow them
  });
});
