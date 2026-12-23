// The way back to the list a person came from (MediaHero.Back, <b-back>; the owner, 21 Dec: back always leads to the same list at the same place). base sends no referrer, so the pages remember it themselves: every page
// that loads this module (the media rows, the bar, the banner) and holds no <b-back> is a LIST, whatever it is (the library, the favourites, a medium, a search, the calendar): it writes its own path and query into sessionStorage
// ("base.lists", the last 20, the newest at the end). A page with a <b-back> is a details page: its key gets the address of the newest list, so also a click with a modifier key opens the right one. A plain click goes back in the
// history to that very entry (the Navigation API; also over the player or another title in between), so the list shows as it was, at the same scroll place; where the browser has no such API, one step back when the list was the page
// before, else the address. Without script, or when the page was opened from outside, the key follows the address the page wrote.
import { onPage } from './dom.js';

const KEY = 'base.lists', MOST = 20;
const read = () => { try { const kept = JSON.parse(sessionStorage.getItem(KEY) ?? '[]'); return Array.isArray(kept) ? kept.filter((one) => typeof one?.at === 'string' && one.at.startsWith('/') && !one.at.startsWith('//')) : []; } catch { return []; } };
const write = (value) => { try { sessionStorage.setItem(KEY, JSON.stringify(value)); } catch { /* storage is off: the key follows its address */ } };
const address = (url) => { const u = new URL(url, location.origin); return u.origin === location.origin ? u.pathname + u.search : null; };
const isList = () => !document.querySelector('b-back');

function record() {
  if (!isList()) { document.querySelectorAll('b-back').forEach((back) => back.aim?.()); return; }
  const at = location.pathname + location.search;
  write([...read().filter((one) => one.at !== at), { at, len: history.length }].slice(-MOST));
}

/** The entry of this tab's history that is the list nearest before this page; null when there is none or the browser cannot say. */
function entry(lists) {
  const all = globalThis.navigation?.entries?.(), now = globalThis.navigation?.currentEntry?.index ?? -1;
  if (!all) return null;
  const known = new Set(lists.map((one) => one.at));
  for (let i = now - 1; i >= 0; i--) if (all[i].url && known.has(address(all[i].url))) return all[i];
  return null;
}

class BBack extends HTMLElement {
  #click = (event) => {
    if (event.defaultPrevented || event.button || event.metaKey || event.ctrlKey || event.shiftKey || event.altKey) return;
    const link = event.target instanceof Element ? event.target.closest('a[href]') : null;
    if (!link) return;
    const lists = read(), to = entry(lists), last = lists.at(-1);
    if (to) { event.preventDefault(); globalThis.navigation.traverseTo(to.key); }
    else if (!globalThis.navigation && last && last.at === address(link.href) && history.length === last.len + 1) { event.preventDefault(); history.back(); }
  };

  /** The address of the list, in place of the one the page wrote. */
  aim() {
    const lists = read(), link = this.querySelector('a[href]'), to = entry(lists), at = to ? address(to.url) : lists.at(-1)?.at;
    if (link && at) link.setAttribute('href', at);
  }

  connectedCallback() { this.addEventListener('click', this.#click); this.aim(); }

  disconnectedCallback() { this.removeEventListener('click', this.#click); }
}

customElements.define('b-back', BBack);
onPage(record);      // also after a soft page change (decision 880)
addEventListener('pageshow', (event) => { if (event.persisted) record(); });
