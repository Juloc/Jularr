// The right click (a long press where the browser says so) wherever something stands for one title: a card, a row, the banner, any place on a title's own page. The menu of a title or a season is read when it is asked for (TitleMenu);
// what has a menu of its own with it ("⋯") shows that one. Words that are marked, fields and links to somewhere else keep the browser's menu, and so does Shift with the right click.
import { openMenuAt } from './c/menu-at.js';
import { askPart } from './c/Swap.js';

const OWN = 'b-menu:has(> details > .menu)';
const SEASON = 'a.season-tab:not([href*="part="], [href*="kind="])';
const THING = '.media-card, .media-item, .media-hero, .episode-tile, .title-keys, li, tr';      // what is about one title as a whole, its keys included
const idOf = (address) => /^\/title\/(\d+)$/.exec(new URL(address, location.href).pathname)?.[1];
const place = document.createElement('div');
place.className = 'context-place';
let asked = 0;

const menuOf = (id, season) => `/title-menu/${id}?${new URLSearchParams({ back: location.pathname + location.search, ...season })}`;

// what is meant at a place: a menu that is on the page, or the address of a title's one
function meant(target) {
  const main = target.closest('main');
  if (!main || target.closest('.menu, input, textarea, select, [contenteditable]') || !getSelection().isCollapsed) return null;
  const tab = target.closest(SEASON);
  if (tab) return menuOf(idOf(tab.href), { season: new URL(tab.href).searchParams.get('season') ?? '' });
  const link = target.closest('a[href]');
  const elsewhere = link && !idOf(link.href);
  for (let host = target; host !== main; host = host.parentElement) {
    const own = host.matches(THING) && !host.matches('.title-keys') ? host.querySelectorAll(OWN) : [];
    if (own.length === 1) return own[0];
    const titles = new Set([...host.querySelectorAll('a[href]'), ...(host.matches('a[href]') ? [host] : [])].map((a) => idOf(a.href)).filter(Boolean));
    if (titles.size === 1 && (!elsewhere || host.matches(THING))) return menuOf([...titles][0]);
    if (titles.size > 1) break;
  }
  const page = idOf(location.href);
  return page && !elsewhere ? menuOf(page) : null;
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
