// <b-endless>: a view that goes on in both directions, sideways (data-axis="x") or down (CODE-06). Without it the view shows the one stretch the server wrote and the bar above it is plain links.
//  1. The stretch before and the one after load when the edge comes near: data-before and data-after are Parts of this server that answer one box with the next elements (data-key) and the address of the part behind them.
//     What the person looks at stays where it is. A failure ends the loading on that side; the links of the bar still work.
//  2. The bar of the calendar (.calbar[data-for] = this id) follows: its date is the stretch in the middle, its arrows and the keys left and right go one stretch, Today goes to today; the address of the page is the stretch on the screen,
//     and the other links of the bar take its day along.
//  3. On a phone the strip of days (.endless-strips) marks the day on the screen; a press on a day goes there.
// The words come from the server (data-long, data-short).
import { fragment } from './dom.js';

const LIMIT_MS = 20000;
const TYPING = 'input, textarea, select, [contenteditable], dialog, .menu, [role=listbox]';

class BEndless extends HTMLElement {
  #view = null;
  #items = null;
  #strips = null;
  #x = false;
  #run = { before: null, after: null };
  #moving = 0;
  #aim = '';
  #frame = 0;
  #timer = 0;
  #key = '';
  #day = null;
  #onScroll = () => { if (!this.#frame) this.#frame = requestAnimationFrame(() => { this.#frame = 0; this.#look(); }); };
  #onEnd = () => { this.#moving = 0; this.#onScroll(); };
  #onBar = (e) => this.#bar(e);
  // a card that swapped itself (Swap.js) left the address of its own stretch: back to the one on the screen
  #onSwap = () => setTimeout(() => { if (this.isConnected) this.#here(this.#head(this.#key)); });
  #onKey = (e) => {
    if (e.defaultPrevented || e.altKey || e.ctrlKey || e.metaKey || e.shiftKey || (e.key !== 'ArrowLeft' && e.key !== 'ArrowRight') || e.target.closest?.(TYPING)) return;
    e.preventDefault();
    this.#step(e.key === 'ArrowLeft' ? 'before' : 'after');
  };

  connectedCallback() {
    this.#view = this.querySelector('.endless-view');
    this.#items = this.querySelector('.endless-items');
    this.#strips = this.querySelector('.endless-strips');
    if (!this.#view || !this.#items) return;
    this.#x = this.dataset.axis === 'x';
    this.#view.addEventListener('scroll', this.#onScroll, { passive: true });
    this.#view.addEventListener('scrollend', this.#onEnd);
    this.#strips?.addEventListener('scroll', this.#onScroll, { passive: true });
    this.#strips?.addEventListener('click', this.#onBar);
    addEventListener('resize', this.#onScroll);
    document.addEventListener('keydown', this.#onKey);
    document.addEventListener('click', this.#onBar);
    document.addEventListener('base-swapped', this.#onSwap);      // the card may have left the page with its form
    const named = location.hash.length > 1 ? this.#items.querySelector(`#${CSS.escape(location.hash.slice(1))}`) : null;
    const spot = named ? (this.#x ? named.closest('[data-key]') : named) : this.#spot(this.#items.querySelector('[data-key]')?.dataset.key);
    if (spot) this.#go(spot, false);
    this.#look();
  }

  disconnectedCallback() {
    removeEventListener('resize', this.#onScroll);
    document.removeEventListener('keydown', this.#onKey);
    document.removeEventListener('click', this.#onBar);
    document.removeEventListener('base-swapped', this.#onSwap);
    if (this.#frame) cancelAnimationFrame(this.#frame);
    clearTimeout(this.#timer);
    this.#frame = 0;
  }

  /* ---- places ---- */
  get #size() { return this.#x ? this.#view.clientWidth - this.#rail : this.#view.clientHeight; }
  get #rail() { return this.#x ? this.#items.querySelector(':scope > .rw-hours')?.offsetWidth ?? 0 : 0; }
  get #at() { return this.#x ? this.#view.scrollLeft : this.#view.scrollTop; }
  #edge(el) {
    const a = el.getBoundingClientRect(), b = this.#view.getBoundingClientRect();
    return this.#x ? a.left - b.left - this.#rail : a.top - b.top;
  }
  #elements() { return [...this.#items.querySelectorAll(':scope > [data-key]')]; }
  #head(key) { return this.#items.querySelector(`:scope > [data-key="${CSS.escape(key)}"][data-long]`); }
  // one day fills the view: a phone
  get #single() { const el = this.#items.querySelector(':scope > [data-key]'); return this.#x && el !== null && el.offsetWidth > this.#size * 0.6; }

  // where a stretch is entered: at today when it has it (a phone's one day; the row of today in a list), else at its start
  #spot(key) {
    const head = key ? this.#head(key) : null;
    if (!head) return null;
    if (!head.dataset.today) return head;
    if (this.#x) return this.#single ? this.#items.querySelector(':scope > .today') ?? head : head;
    return (head.querySelector('.mgrid') ? null : head.querySelector('.srow:has(> .today)')) ?? head;       // a month is entered at its grid
  }

  // the view runs to a place (a browser without scrollend: at most this long)
  get #running() { return this.#moving > 0 && performance.now() - this.#moving < 1200; }

  #go(el, smooth) {
    this.#aim = el.closest('[data-key]')?.dataset.key ?? '';
    const by = this.#edge(el);
    if (Math.abs(by) < 2) return;
    const calm = !smooth || matchMedia('(prefers-reduced-motion: reduce)').matches;
    if (!calm) this.#moving = performance.now();
    this.#view.scrollBy({ [this.#x ? 'left' : 'top']: by, behavior: calm ? 'instant' : 'smooth' });
    if (calm) this.#look();
  }

  /* ---- what is on the screen ---- */
  #look() {
    if (!this.isConnected) return;
    this.#near();
    const all = this.#elements();
    if (!all.length) return;
    const middle = this.#x ? this.#size / 2 : this.#size * 0.35;
    let now = all[0];
    for (const el of all) { if (this.#edge(el) <= middle) now = el; else break; }
    if (this.#x && this.#single && now !== this.#day) this.#markDay(now);
    if (now.dataset.key !== this.#key) this.#name(now.dataset.key);
  }

  #name(key) {
    const head = this.#head(key);
    if (!head) return;
    const first = this.#key === '';
    this.#key = key;
    if (first) return;                          // the server wrote the bar and the address of the first stretch
    const bar = this.#follower();
    if (bar) {
      const long = bar.querySelector('.calbar-long'), short = bar.querySelector('.calbar-short');
      if (long) long.textContent = head.dataset.long;
      if (short) short.textContent = head.dataset.short;
    }
    clearTimeout(this.#timer);
    this.#timer = setTimeout(() => {
      this.#here(head);
      const day = head.dataset.today || key;
      for (const link of bar?.querySelectorAll('.calbar-end a[href]') ?? []) { const to = new URL(link.href); to.searchParams.set('day', day); link.href = to; }
    }, 200);
  }

  #here(head) {
    const here = head ? new URL(head.dataset.href, location.href) : null;
    if (here && here.origin === location.origin && here.href !== location.href) history.replaceState(history.state, '', here);
  }

  #markDay(el) {
    this.#day = el;
    if (!this.#strips) return;
    for (const link of this.#strips.querySelectorAll('a')) {
      const on = link.getAttribute('href') === `#${el.id}`;
      link.classList.toggle('on', on);
      if (on) { link.setAttribute('aria-current', 'page'); const strip = link.closest('.endless-strip'); this.#strips.scrollTo({ left: strip.offsetLeft, behavior: 'smooth' }); }
      else link.removeAttribute('aria-current');
    }
  }

  #follower() { return document.querySelector(`.calbar[data-for="${CSS.escape(this.id)}"]`); }

  /* ---- the bar, the keys, the strip ---- */
  #bar(e) {
    if (e.defaultPrevented || e.ctrlKey || e.metaKey || e.shiftKey || e.button) return;
    const link = e.target.closest?.('a[href]');
    if (!link) return;
    if (this.#strips?.contains(link)) {
      const day = this.#items.querySelector(link.getAttribute('href'));
      if (day) { e.preventDefault(); this.#go(day, true); }
      return;
    }
    const bar = link.closest('.calbar');
    if (!bar || bar.dataset.for !== this.id) return;
    if (link.matches('.calbar-today')) {
      const head = this.#items.querySelector(':scope > [data-today]');
      if (head) { e.preventDefault(); this.#go(this.#spot(head.dataset.key), true); }
      return;
    }
    if (!link.closest('.calbar-step')) return;
    const side = link.matches(':first-child') ? 'before' : 'after';
    if (!this.dataset[side] && !this.#beside(side)) return;
    e.preventDefault();
    this.#step(side).then((moved) => { if (!moved) location.assign(link.href); });
  }

  // the first element of the stretch beside the one on the screen, or beside the one the view is running to (a second press while it runs goes one further)
  #beside(side) {
    const keys = [...new Set(this.#elements().map((el) => el.dataset.key))];
    const key = keys[keys.indexOf(this.#running && this.#aim || this.#key) + (side === 'before' ? -1 : 1)];
    return key ? this.#head(key) : null;
  }

  async #step(side) {
    const to = this.#beside(side) ?? (await this.#more(side) ? this.#beside(side) : null);
    if (!to) return false;
    this.#go(to, true);
    return true;
  }

  /* ---- more ---- */
  #near() {
    // while the view runs to a place nothing is put in before it (that would stop it); the end of the run looks again
    const far = this.#size * (this.#single ? 2.5 : 0.95);
    const strip = this.#single ? this.#strips : null;
    const span = this.#x ? this.#view.scrollWidth - this.#view.clientWidth : this.#view.scrollHeight - this.#view.clientHeight;
    if (!this.#running && (this.#at < far || strip && strip.scrollLeft < strip.clientWidth / 2)) this.#more('before');
    if (span - this.#at < far || strip && strip.scrollWidth - strip.clientWidth * 1.5 < strip.scrollLeft) this.#more('after');
  }

  #more(side) {
    if (!this.dataset[side]) return Promise.resolve(false);
    this.#run[side] ??= this.#fetch(side).finally(() => { this.#run[side] = null; this.#onScroll(); });
    return this.#run[side];
  }

  async #fetch(side) {
    try {
      const address = new URL(this.dataset[side], location.href);
      if (address.origin !== location.origin) throw new Error('days come from this server only');
      const answer = await fetch(address, { credentials: 'same-origin', headers: { 'X-Base-Part': '1', Accept: 'text/html' }, signal: AbortSignal.timeout(LIMIT_MS), redirect: 'error' });
      if (!answer.ok) throw new Error('status ' + answer.status);
      const box = fragment(await answer.text()).firstElementChild;
      if (!box || !this.isConnected) return false;
      const strips = [...box.children].filter((n) => n.matches('.endless-strip'));
      const items = [...box.children].filter((n) => n.matches('[data-key]'));
      this.#put(this.#items, items, side, this.#view, () => this.#items.querySelector(':scope > [data-key]'));
      if (this.#strips) this.#put(this.#strips, strips, side, this.#strips, () => this.#strips.firstElementChild);
      if (box.dataset[side]) this.dataset[side] = box.dataset[side]; else delete this.dataset[side];
      return items.length > 0;
    } catch {
      delete this.dataset[side];                // no more asking on this side; the arrows are links
      return false;
    }
  }

  // before: the elements come in ahead of the first one and the view moves by the room they took, so nothing on the screen moves
  #put(into, nodes, side, view, first) {
    if (side === 'after') { into.append(...nodes); return; }
    const anchor = first();
    if (!anchor) { into.prepend(...nodes); return; }
    const place = () => { const r = anchor.getBoundingClientRect(); return this.#x ? r.left : r.top; };
    const was = place();
    anchor.before(...nodes);
    const by = place() - was;
    if (Math.abs(by) > 0.5) view.scrollBy({ [this.#x ? 'left' : 'top']: by, behavior: 'instant' });
  }
}

customElements.define('b-endless', BEndless);
