// The right click on what stands for a title: a card, a row, a season, an episode (a long press on a phone that says so). An episode has its menu with it ("⋯"), the others' is read when it is asked for (TitleMenu).
// Shift and the right click stay the browser's own menu.
import { openMenuAt } from './c/menu-at.js';
import { askPart } from './c/Swap.js';

const HOSTS = '.episode-tile, .media-card, .media-item, a.season-tab:not([href*="part="], [href*="kind="])';
const id = (link) => link && /^\/title\/(\d+)$/.exec(new URL(link.href).pathname)?.[1];
const place = document.createElement('div');
place.className = 'context-place';
let asked = 0;

function address(host) {
  const link = host.matches('a') ? host : [...host.querySelectorAll('a[href]')].find(id);
  if (!id(link)) return null;
  const query = new URLSearchParams({ back: location.pathname + location.search });
  if (host.matches('a')) query.set('season', new URL(host.href).searchParams.get('season') ?? '');
  return `/title-menu/${id(link)}?${query}`;
}

async function open(host, x, y) {
  const turn = ++asked;
  const own = host.matches('.episode-tile') && host.querySelector('b-menu');
  const menu = own ? own.cloneNode(true) : await askPart(address(host)).catch(() => null);
  if (turn !== asked || !menu) return;
  place.replaceChildren(menu);
  document.body.append(place);
  const details = place.querySelector('details');
  if (details?.querySelector('.menu-item')) openMenuAt(details, x, y);
}

document.addEventListener('contextmenu', (event) => {
  const host = event.target instanceof Element && !event.target.closest('.menu, input, textarea') && event.target.closest(HOSTS);
  if (!host || event.shiftKey || !(host.matches('.episode-tile') ? host.querySelector('b-menu') : address(host))) return;
  event.preventDefault();
  open(host, event.clientX, event.clientY);
});
