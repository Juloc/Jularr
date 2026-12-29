// The right click (a long press where the browser says so) wherever something stands for one title: a card, a row, the banner, any place on a title's own page; the empty ground has the page's own menu (PageMenu). The menu of a title or a season is read when it is asked for (TitleMenu);
// what has a menu of its own with it ("⋯") shows that one. Words that are marked, fields and links to somewhere else keep the browser's menu, and so does Shift with the right click.
import { openMenuAt } from './c/menu-at.js';
import { askPart } from './c/Swap.js';

const OWN = 'b-menu:has(> details > .menu)';
const SEASON = 'a.season-tab:not([href*="part="], [href*="kind="])';
const THING = '.media-card, .media-item, .media-hero, .episode-tile, .episode-row, .title-head, li, tr';      // what is about one title as a whole, its keys included
const idOf = (address) => /^\/title\/(\d+)$/.exec(new URL(address, location.href).pathname)?.[1];
const place = document.createElement('div');
place.className = 'context-place';
let asked = 0;

const menuOf = (id, season) => `/title-menu/${id}?${new URLSearchParams({ back: location.pathname + location.search, ...season })}`;

// the empty ground: what the page itself has, by its own keys
function menuOfPage() {
  const query = new URLSearchParams({ back: location.pathname + location.search });
  for (const [name, key] of [['view', 'main .media-view-key[href]:not([aria-current])'], ['select', '.act-menu a[href*="sel=1"]']]) {
    const link = document.querySelector(key);
    if (link) query.set(name, link.pathname + link.search);
  }
  return `/page-menu?${query}`;
}

// what is meant at a place: a menu that is on the page, or the address of a title's one
function meant(target) {
  const main = target.closest('main, .shell-head');
  if (!main || target.closest('details[open] > .menu, input, textarea, select, [contenteditable]') || !getSelection().isCollapsed) return null;
  const tab = target.closest(SEASON);
  if (tab) return menuOf(idOf(tab.href), { season: new URL(tab.href).searchParams.get('season') ?? '' });
  const link = target.closest('a[href]');
  const elsewhere = link && !idOf(link.href);
  for (let host = target; host !== main; host = host.parentElement) {
    const own = host.matches(THING) && !host.matches('.title-head') ? host.querySelectorAll(OWN) : [];
    if (own.length === 1) return own[0];
    const titles = new Set([...host.querySelectorAll('a[href]'), ...(host.matches('a[href]') ? [host] : [])].map((a) => idOf(a.href)).filter(Boolean));
    if (titles.size === 1 && (!elsewhere || host.matches(THING))) return menuOf([...titles][0]);
    if (titles.size > 1) break;
  }
  const page = idOf(location.href);
  if (page && !elsewhere) return menuOf(page);
  return target.closest('a, button, label, summary, video, iframe') ? null : menuOfPage();
}

document.addEventListener('contextmenu', async (event) => {
  const what = !event.shiftKey && !event.defaultPrevented && event.target instanceof Element && meant(event.target);
  if (!what) return;
  event.preventDefault();
  const turn = ++asked;
  const menu = typeof what === 'string' ? await askPart(what).catch(() => null) : what.cloneNode(true);
  if (turn !== asked || !menu) return;
  place.replaceChildren(menu);
  document.body.append(place);
  const details = place.querySelector('details');
  if (details?.querySelector('.menu-item')) openMenuAt(details, event.clientX, event.clientY);
});
