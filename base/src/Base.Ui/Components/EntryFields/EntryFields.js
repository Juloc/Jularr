// A score (ScoreField): its thin slider and its number say the same; only the number is posted. Inside <b-scores> (ScoreSet) the scores give their average to the total, until the person sets the total; the key beside its label takes the average again.
// One listener on the document, so a field a swap brings is kept too. Without this script the number works alone (EntryFields.css hides the slider).

/** The average of the scores that are given (0 and empty are none), in steps of the total's field; null when there is none. */
export function average(scores, step) {
  const given = scores.map(Number).filter((n) => n > 0);
  if (!given.length) return null;
  const sum = given.reduce((a, b) => a + b, 0) / given.length;
  return Number((Math.round(sum / step + 1e-9) * step).toFixed(2));
}

const numberOf = (field) => field.querySelector('input[data-score]');

function pull(field) {      // the slider follows the number
  const number = numberOf(field), range = field.querySelector('input[type=range]');
  if (!range || !number) return;
  range.value = number.value || 0;
  range.style.setProperty('--p', Math.min(100, Math.max(0, (Number(number.value) || 0) / Number(range.max) * 100)) + '%');
}

function total(set, own) {
  const field = set?.querySelector('input[data-score=total]');
  if (!field) return;
  const box = field.closest('.score-field'), kept = box.querySelector('input[type=hidden]'), key = box.querySelector('[data-score-auto]');
  if (own !== undefined) kept.value = own ? '1' : '0';
  const mean = average([...set.querySelectorAll('input[data-score=part]')].map((i) => i.value), Number(field.step) || 1);
  if (kept.value !== '1' && mean !== null) { field.value = mean; pull(box); }
  key.hidden = kept.value !== '1' || mean === null;
  box.querySelector('[data-score-mean]').hidden = kept.value === '1' || mean === null;
}

if (typeof document !== 'undefined') {
  document.addEventListener('input', (e) => {
    const box = e.target instanceof HTMLInputElement ? e.target.closest('.score-field') : null, number = box && numberOf(box);
    if (!number) return;
    if (e.target.type === 'range') number.value = Number(e.target.value) || ''; else pull(box);
    total(box.closest('b-scores'), number.dataset.score === 'total' ? number.value !== '' : undefined);
  });
  document.addEventListener('change', (e) => {      // the slider has no name of its own: its number tells the form
    if (e.target instanceof HTMLInputElement && e.target.type === 'range') e.target.closest('.score-field')?.querySelector('input[data-score]')?.dispatchEvent(new Event('change', { bubbles: true }));
  });
  document.addEventListener('click', (e) => {
    const key = e.target instanceof Element ? e.target.closest('[data-score-auto]') : null;
    if (!key) return;
    const number = numberOf(key.closest('.score-field'));
    total(key.closest('b-scores'), false);
    number.focus();
    number.dispatchEvent(new Event('change', { bubbles: true }));
  });
}
