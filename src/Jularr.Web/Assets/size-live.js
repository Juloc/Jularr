// Stopgap for base's size slider (b-viewsize): it gives every move to every card of the page, also to the ones nobody sees, and works out the style of all of them again. That is too slow with many rows.
// While the slider is dragged only the rows in the window follow here, and one property of a row's list moves all its cards; when it is let go base sets the size of the whole page and keeps it, as before.
// The title at the top of the window stays where it is.
const SLIDER = 'b-viewsize input[type="range"]';
const STRIPS = '.media-pic > :is(.media-play, .media-plus, .media-key), .media-corner, .media-fav';
// the sizes Media.css gives a key (--tool) and the sign (--mark) on a cover of a width
const clamp = (min, value, max) => Math.min(max, Math.max(min, value));
const tool = (width) => clamp(24, width * 0.14 + 9, 40);
const mark = (width) => clamp(18, width * 0.15 + 5, 44);
const GROWN = 4;      // the most a key can grow

let live = null;      // the rows that follow, and the title at the top of the window
let frame = 0;

const inWindow = (r) => r.bottom > 0 && r.top < innerHeight && r.right > 0 && r.left < innerWidth;

function scroller(el) {
  for (let p = el.parentElement; p && p !== document.body; p = p.parentElement) {
    if (!p.classList.contains('swipe') && p.scrollHeight > p.clientHeight && /auto|scroll/.test(getComputedStyle(p).overflowY)) return p;
  }
  return window;
}

function begin() {
  const now = { rows: new Map(), waiting: new Set(document.querySelectorAll('.media-row')), top: null, probes: {} };
  for (const row of now.waiting) {
    if (!inWindow(row.getBoundingClientRect())) continue;
    for (const el of row.querySelectorAll('.media-list > li, .media-items > li')) {
      const r = el.getBoundingClientRect();
      if (inWindow(r)) { now.top = { el, at: r.top, box: scroller(el) }; return now; }
    }
  }
  return now;
}

// how far the keys and signs stand from the edge: a share of the cover, so it would have them all worked out again with every move
function gapOf(list) {
  const strip = list.querySelector(STRIPS);
  return strip ? getComputedStyle(strip).paddingTop : '';
}

// an empty row after the real ones, so the stylesheet alone says how wide a card of a size is
function probe(row, wrap) {
  const outer = document.createElement('div');
  outer.className = 'media-row sized size-probe';
  outer.setAttribute('aria-hidden', 'true');
  outer.innerHTML = `<div class="${wrap ? 'media-wrap' : 'media-scroll'}"><ul class="media-list"><li></li></ul></div>`;
  outer.style.width = row.clientWidth + 'px';
  row.parentElement.append(outer);
  return { outer, card: outer.querySelector('li') };
}

// the rows that are in the window and do not follow yet; measured first, then written
function join() {
  const news = [];
  for (const row of live.waiting) {
    if (!inWindow(row.getBoundingClientRect())) continue;
    const list = row.querySelector('.media-list'), pic = list?.querySelector('.media-pic');
    // a top ten (its digits grow too) and the list view take the size itself
    const plain = pic && !list.querySelector('.ranked');
    news.push([row, { list: plain ? list : null, pic, width: pic?.clientWidth ?? 0, gap: pic ? gapOf(list) : '', wrap: list?.parentElement.classList.contains('media-wrap') }]);
  }
  for (const [row, about] of news) {
    live.waiting.delete(row);
    live.rows.set(row, about);
    about.moves = [];
    if (about.pic) {
      row.style.setProperty('--live-w', about.width + 'px');
      row.style.setProperty('--live-gap', about.gap);
      row.classList.add('live');
      for (const strip of row.querySelectorAll(STRIPS)) {
        const run = strip.animate({ scale: ['0', String(GROWN)] }, { duration: GROWN * 1000, fill: 'both' });
        run.pause();
        about.moves.push([run, strip.classList.contains('media-corner')]);
      }
    }
    if (!about.list) row.classList.add('sized');
    else live.probes[about.wrap] ??= probe(row, about.wrap);
  }
  return news.length > 0;
}

function move(value) {
  frame = 0;
  live ??= begin();
  live.moved = true;
  join();
  // smaller cards let further rows into the window: they follow in the same frame
  for (let round = 0; round < 3; round++) {
    for (const { outer } of Object.values(live.probes)) outer.style.setProperty('--media-size', value);
    const wide = {};
    for (const [wrap, { card }] of Object.entries(live.probes)) wide[wrap] = card.getBoundingClientRect().width;
    for (const [row, { list, wrap }] of live.rows) {
      if (!list) row.style.setProperty('--media-size', value);
      else if (wrap) list.style.gridTemplateColumns = `repeat(auto-fill, ${wide[wrap]}px)`;
      else list.style.gridAutoColumns = wide[wrap] + 'px';
    }
    if (!join()) break;
  }
  const sizes = [...live.rows.values()].filter((row) => row.pic).map((row) => [row, row.pic.clientWidth]);
  const moved = live.top ? live.top.el.getBoundingClientRect().top - live.top.at : 0;
  for (const [row, width] of sizes) {
    if (row.shown === width) continue;
    row.shown = width;
    const key = tool(width) / tool(row.width) * 1000, sign = mark(width) / mark(row.width) * 1000;
    for (const [run, corner] of row.moves) run.currentTime = corner ? sign : key;
  }
  if (moved) live.top.box.scrollBy({ top: moved, behavior: 'instant' });
}

// measured when the finger comes down, so the first step is as quick as the others
addEventListener('pointerdown', (event) => {
  if (live || !(event.target instanceof Element) || !event.target.matches(SLIDER)) return;
  live = begin();
  join();
}, true);

addEventListener('input', (event) => {
  if (!(event.target instanceof Element) || !event.target.matches(SLIDER)) return;
  event.stopImmediatePropagation();
  event.target.style.setProperty('--p', event.target.value + '%');      // the filled part of the bar (base's kit.js, which does not hear this event)
  if (live) live.moved = true;
  if (!frame) frame = requestAnimationFrame(() => move(event.target.value));
}, true);

// put back what the rows had before
function end() {
  cancelAnimationFrame(frame);
  frame = 0;
  for (const { outer } of Object.values(live.probes)) outer.remove();
  for (const [row, { list, moves }] of live.rows) {
    row.classList.remove('live');
    for (const name of ['--media-size', '--live-w', '--live-gap']) row.style.removeProperty(name);
    list?.style.removeProperty('grid-template-columns');
    list?.style.removeProperty('grid-auto-columns');
    for (const [run] of moves) run.cancel();
  }
}

// let go without a move: nothing changes, so there is no 'change'
for (const type of ['pointerup', 'pointercancel']) addEventListener(type, () => {
  if (live && !live.moved) { end(); live = null; }
}, true);

// let go: base's own handler runs between these two and gives the size to the whole page
addEventListener('change', (event) => {
  if (!(event.target instanceof Element) || !event.target.matches(SLIDER)) return;
  live ??= begin();
  end();
}, true);
addEventListener('change', (event) => {
  if (!live || !(event.target instanceof Element) || !event.target.matches(SLIDER)) return;
  const { top } = live;
  live = null;
  if (!top) return;
  const moved = top.el.getBoundingClientRect().top - top.at;
  if (moved) top.box.scrollBy({ top: moved, behavior: 'instant' });
});
