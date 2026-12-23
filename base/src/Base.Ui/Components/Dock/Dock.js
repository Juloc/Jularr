import { onPage } from './dom.js';

onPage(() => {
/* Decision 806: the current place is centred in the swiping row (its own scrollLeft; the page stays). */
const row = document.querySelector('.shell-tabs .tabs-scroll'), cur = row?.querySelector('[aria-current="page"]');
const center = () => { if (cur && getComputedStyle(row).direction === 'ltr') row.scrollLeft = cur.offsetLeft - (row.clientWidth - cur.offsetWidth) / 2; };
center();

/* Look 3D (decision 861): the slots share the whole row (CSS: flex 1 from 0, so no empty ends); a slot is never narrower than its name needs, the name plus 28 px, so the key (the slot minus 8 px) keeps 10 px at each side of the name
   and a name is always narrower than its key; at least 46 px. A long name takes what it needs and the others give it (the row's own flex). When the names together need a little more than the row, the room beside them gives way first (24, 20, then 16 px), so five places
   stand whole on a phone; only when that is not enough it swipes. Once, after the fonts are there. */
if (row) document.fonts.ready.then(() => {
  const places = [...row.children], names = places.map((a) => a.querySelector(':scope > span:last-child')?.scrollWidth ?? 0);
  const slots = (pad) => names.map((name) => Math.max(46, Math.ceil(name + pad)));
  const wide = slots([28, 24, 20, 16].find((pad) => slots(pad).reduce((all, one) => all + one, 0) <= row.clientWidth) ?? 28);
  places.forEach((a, i) => { a.style.minWidth = `${wide[i]}px`; });
  center();
});
});
