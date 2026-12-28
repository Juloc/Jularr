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

// Rows that scroll sideways glide: while the slider moves, one scale of a row's list and one shift of the row are all that changes, which the browser draws without working out the page again.
// As soon as the slider rests for a moment the page is laid out for real, so the words and keys have their own size again.
const REST = 130;
let rest = 0;

let live = null;      // the rows that follow, and the title at the top of the window
let frame = 0;

const inWindow = (r) => r.bottom > 0 && r.top < innerHeight && r.right > 0 && r.left < innerWidth;

function scroller(el) {
  for (let p = el.parentElement; p && p !== document.body; p = p.parentElement) {
    if (!p.classList.contains('swipe') && p.scrollHeight > p.clientHeight && /auto|scroll/.test(getComputedStyle(p).overflowY)) return p;
  }
  return window;
}

// the smallest cards let this much more of a page into the window than the usual ones
const REACH = 2.6;

function begin() {
  // further titles are read when the slider is let go: put into the page in the middle of a move they would hold it up
  for (const pager of document.querySelectorAll('b-pager')) pager.classList.add('size-wait');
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

// a cover that is there keeps its file: with a new width the browser would choose and load another one for every card, in the middle of the move
const kept = new WeakMap();
function keepPictures(row) {
  const all = [];
  for (const img of row.querySelectorAll('img[srcset]')) if (!kept.has(img) && img.complete && img.naturalWidth) all.push([img, img.clientWidth]);
  for (const [img, width] of all) if (width) { kept.set(img, width); img.sizes = width + 'px'; }
}

// an arrow of a row that goes on or off has the browser work out the whole page again (rules with body:has): what base sets during the move is given to it when the slider is let go
const arrows = new Map();
function holdArrows(row) {
  for (const arrow of row.querySelectorAll('.media-arrow')) {
    if (arrows.has(arrow)) continue;
    arrows.set(arrow, arrow.disabled);
    Object.defineProperty(arrow, 'disabled', { configurable: true, get: () => arrows.get(arrow), set: (off) => arrows.set(arrow, off) });
  }
}
function giveArrows() {
  for (const [arrow, off] of arrows) {
    delete arrow.disabled;
    if (arrow.disabled !== off) arrow.disabled = off;
  }
  arrows.clear();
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
  // as wide inside as the real one: on a phone it is narrower than the row
  const real = row.querySelector('.media-scroll, .media-wrap'), box = getComputedStyle(real), inner = outer.firstChild;
  outer.style.width = row.clientWidth + 'px';
  inner.style.cssText = `box-sizing: content-box; width: ${real.clientWidth - parseFloat(box.paddingLeft) - parseFloat(box.paddingRight)}px; margin: 0; padding-inline: 0`;
  if (wrap) inner.querySelector('li').style.cssText = 'width: var(--card-w); justify-self: start';      // the least it may be, not what a phone's grid makes of it
  row.parentElement.append(outer);
  return { outer, card: outer.querySelector('li') };
}

// the rows that are in the window and do not follow yet; measured first, then written
function join() {
  const news = [];
  for (const row of live.waiting) {
    const r = row.getBoundingClientRect();
    if (r.bottom <= 0 || r.top >= innerHeight * (live.moved ? 1 : 2)) continue;
    const list = row.querySelector('.media-list'), pic = list?.querySelector('.media-pic');
    // a top ten (its digits grow too) and the list view take the size itself
    const plain = pic && !list.querySelector('.ranked');
    news.push([row, { list: plain ? list : null, pic, width: pic?.clientWidth ?? 0, column: list?.children[0]?.getBoundingClientRect().width, gap: pic ? gapOf(list) : '', wrap: list?.parentElement.classList.contains('media-wrap'), spread: list && getComputedStyle(list).justifyContent === 'space-between' }]);
  }
  for (const [row] of news) {
    keepPictures(row);
    holdArrows(row);
    // what a smaller size lets in is worked out before the first move, not in the middle of it
    const near = [...row.querySelectorAll('.media-list > li')].filter((li) => { const r = li.getBoundingClientRect(); return r.bottom > -innerHeight && r.top < innerHeight * REACH && r.left < innerWidth * REACH && r.right > 0; });
    for (const li of near) li.classList.add('near');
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
      sized(about, about.width);
    }
    if (about.list && !about.wrap) about.list.style.gridAutoColumns = about.column + 'px';      // as wide as they are until the first move
    if (!about.list) row.classList.add('sized');
    else live.probes[about.wrap] ??= probe(row, about.wrap);
  }
  return news.length > 0;
}

// how wide a card is at each size, read once from an empty row
function widths(row, wrap) {
  const { outer } = probe(row, wrap);
  const one = outer.querySelector('li'), all = [];
  for (let i = 0; i <= 25; i++) { outer.style.setProperty('--media-size', i * 4); all.push(one.getBoundingClientRect().width); }
  outer.remove();
  return (value) => { const at = Math.min(24, Math.floor(value / 4)); return all[at] + (all[at + 1] - all[at]) * (value / 4 - at); };
}

// where every row stands before it glides; null when one of them cannot (the list view). A grid that wraps is laid out anew only when one card more or less fits beside the others; in between it glides too
function start() {
  const rows = [];
  for (const [row, about] of live.rows) {
    if (!about.pic) return null;
    if (about.wrap) {
      const list = row.querySelector('.media-list');
      rows.push({ row, list, about, width: about.pic.clientWidth, wide: list.getBoundingClientRect().width, gap: parseFloat(getComputedStyle(list).columnGap) || 0, spread: about.spread, top: row.getBoundingClientRect().top, cards: [...list.querySelectorAll(':scope > .near')], all: [...list.children] });
      continue;
    }
    const scroll = row.querySelector('.media-scroll'), list = row.querySelector('.media-list'), pic = about.pic, next = list.children[1];
    const width = pic.clientWidth, pitch = next ? next.getBoundingClientRect().left - list.children[0].getBoundingClientRect().left : width;
    rows.push({ row, scroll, list, width, height: pic.clientHeight, pitch: Math.abs(pitch), left: scroll.scrollLeft, top: row.getBoundingClientRect().top });
  }
  if (!rows.some((r) => r.scroll)) return null;
  live.widthOf ??= widths(rows.find((r) => r.scroll).row, false);
  const grid = rows.find((r) => !r.scroll);
  if (grid) live.wrapOf ??= widths(grid.row, true);
  rows.sort((a, b) => a.top - b.top);
  for (const { row, list, left, scroll } of rows) {
    list.style.transformOrigin = (left ?? 0) + 'px 0';
    row.classList.add('glides');
  }
  return rows;
}

function glide(value) {
  frame = 0;
  live ??= begin();
  if (!live.rows.size) join();
  live.glide ??= start();
  live.moved = true;
  if (!live.glide) return move(value);
  const to = live.widthOf(+value);
  const flat = live.glide.filter((r) => r.scroll);
  live.at ??= (flat.find((r) => !r.row.querySelector('.ranked')) ?? flat[0]).width;
  let down = 0;
  for (const r of live.glide) {
    if (!r.scroll) {
      r.row.style.transform = down ? `translateY(${down}px)` : '';
      const least = live.wrapOf(+value), across = Math.max(1, Math.floor((r.wide + r.gap + 0.01) / (least + r.gap)));
      const wide = r.spread ? least : (r.wide - (across - 1) * r.gap) / across;      // a phone's cards share the whole width
      if (across !== r.across) {
        r.across = across;
        r.width = wide;
        r.list.style.gridTemplateColumns = `repeat(${across}, ${wide}px)`;
        sized(r.about, wide);
      }
      // the cards that can be seen, each from its own place: the grid stays as wide as it is, what is left over is between them
      const grown = wide / r.width, step = r.spread && across > 1 ? (r.width - wide) / (across - 1) : wide - r.width, height = r.about.pic.clientHeight * (grown - 1);
      for (const li of r.cards) {
        const at = r.all.indexOf(li);
        li.style.transform = `translate(${at % across * step}px, ${Math.floor(at / across) * height}px) scale(${grown})`;
      }
      continue;
    }
    const grown = to / live.at;
    r.scale = (r.pitch + r.width * (grown - 1)) / r.pitch;
    r.list.style.transform = `scale(${r.scale})`;
    r.row.style.transform = down ? `translateY(${down}px)` : '';
    down += r.height * (grown - 1);
  }
  clearTimeout(rest);
  rest = setTimeout(() => { land(); move(value); keepLeft(); live.glide = start(); live.at = null; }, REST);
}

// the rows stand still again; the card at their left edge stays there
let lefts = [];
function land() {
  clearTimeout(rest);
  if (!live?.glide) return;
  lefts = live.glide.filter((r) => r.left > 0 && r.scale).map((r) => [r.scroll, r.left * r.scale]);
  for (const { row, list, cards } of live.glide) {
    row.style.transform = list.style.transform = list.style.transformOrigin = '';
    for (const li of cards ?? []) li.style.transform = '';
    row.classList.remove('glides');
  }
  live.glide = null;
}
function keepLeft() {
  for (const [scroll, left] of lefts) scroll.scrollTo({ left, behavior: 'instant' });
  lefts = [];
}

// the keys and signs of a row's cards at the size its covers have now
function sized(row, width = row.pic.clientWidth) {
  if (row.shown === width) return;
  row.shown = width;
  const key = tool(width) / tool(row.width) * 1000, sign = mark(width) / mark(row.width) * 1000;
  for (const [run, corner] of row.moves) run.currentTime = corner ? sign : key;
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
    for (const [row, { list, wrap, spread }] of live.rows) {
      if (!list) row.style.setProperty('--media-size', value);
      else if (wrap) list.style.gridTemplateColumns = `repeat(auto-fill, ${spread ? wide[wrap] + 'px' : `minmax(${wide[wrap]}px, 1fr)`})`;
      else list.style.gridAutoColumns = wide[wrap] + 'px';
    }
    if (!join()) break;
  }
  const sizes = [...live.rows.values()].filter((row) => row.pic).map((row) => [row, row.pic.clientWidth]);
  const moved = live.top ? live.top.el.getBoundingClientRect().top - live.top.at : 0;
  for (const [row, width] of sizes) sized(row, width);
  if (moved) live.top.box.scrollBy({ top: moved, behavior: 'instant' });
}

// got ready when the pointer reaches the slider, at the latest when a finger comes down: so the first step is as quick as the others
for (const type of ['pointerover', 'pointerdown']) addEventListener(type, (event) => {
  if (live || !(event.target instanceof Element) || !event.target.matches(SLIDER)) return;
  live = begin();
  join();
  live.glide = start();
}, true);

addEventListener('input', (event) => {
  if (!(event.target instanceof Element) || !event.target.matches(SLIDER)) return;
  event.stopImmediatePropagation();
  event.target.style.setProperty('--p', event.target.value + '%');      // the filled part of the bar (base's kit.js, which does not hear this event)
  if (live) live.moved = true;
  if (!frame) frame = requestAnimationFrame(() => glide(event.target.value));
}, true);

// put back what the rows had before
function end() {
  cancelAnimationFrame(frame);
  frame = 0;
  land();
  giveArrows();
  for (const { outer } of Object.values(live.probes)) outer.remove();
  for (const pager of document.querySelectorAll('.size-wait')) pager.classList.remove('size-wait');
  for (const li of document.querySelectorAll('.media-list > .near')) li.classList.remove('near');
  for (const [row, { list, moves }] of live.rows) {
    row.classList.remove('live');
    for (const name of ['--media-size', '--live-w', '--live-gap']) row.style.removeProperty(name);
    list?.style.removeProperty('grid-template-columns');
    list?.style.removeProperty('grid-auto-columns');
    for (const [run] of moves) run.cancel();
  }
}

// gone again without a move: nothing changes, so there is no 'change'
for (const type of ['pointerout', 'pointercancel']) addEventListener(type, (event) => {
  if (live && !live.moved && !event.buttons && event.target instanceof Element && event.target.matches(SLIDER)) { end(); live = null; }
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
  keepLeft();
  // base has just asked for files of the new width: a smaller cover keeps the one it has, only a larger one takes a sharper file
  for (const img of document.querySelectorAll('.media-row img[srcset]')) {
    const before = kept.get(img), now = parseInt(img.sizes, 10);
    if (before && now < before) img.sizes = before + 'px';
    else if (before && now) kept.set(img, now);
  }
  if (!top) return;
  const moved = top.el.getBoundingClientRect().top - top.at;
  if (moved) top.box.scrollBy({ top: moved, behavior: 'instant' });
});
