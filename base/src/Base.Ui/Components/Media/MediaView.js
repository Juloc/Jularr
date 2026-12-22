// <b-viewsize> stands round the size slider of the list bar's view panel and the "Apply" button under it. Without this script the button sends the bar's form and the server keeps the size in the cookie. With it the slider acts live:
// one property on the page (--media-size) that every card and row reads, so nothing is loaded again and what is loaded later has the size too; the card or row at the top of the view stays where it is. On release the size goes into the
// cookie, so the server writes it into the first byte of the next page, and to the app's address when it gave one (data-action), which may keep it with the account. The address and the links then no longer need a size: one in them would
// win over the cookie, so it is taken out.
const YEAR = 365 * 24 * 60 * 60;

// the first card or row that can be seen, and where it stands
function topOfView() {
  for (const el of document.querySelectorAll('.media-card, .media-item')) {
    const r = el.getBoundingClientRect();
    if (r.bottom > 0 && r.top < innerHeight && r.right > 0 && r.left < innerWidth) return { el, top: r.top };
  }
  return null;
}

// what scrolls the element up and down: the nearest box of its own, else the window (a sideways row of cards is not one)
function scroller(el) {
  for (let p = el.parentElement; p && p !== document.body; p = p.parentElement) {
    if (!p.classList.contains('swipe') && p.scrollHeight > p.clientHeight && /auto|scroll/.test(getComputedStyle(p).overflowY)) return p;
  }
  return window;
}

// the address without a size in its query, relative as the page writes it; null when it had none
function without(address, names) {
  const url = new URL(address, location.href);
  if (url.origin !== location.origin || url.pathname !== location.pathname || !names.some((n) => url.searchParams.has(n))) return null;
  for (const n of names) url.searchParams.delete(n);
  return url.pathname + url.search + url.hash;
}

function clearAddresses(names) {
  const here = without(location.href, names);
  if (here) history.replaceState(history.state, '', here);
  for (const link of document.querySelectorAll('a[href]')) {
    const href = link.getAttribute('href');
    const plain = href.startsWith('#') ? null : without(href, names);
    if (plain) link.setAttribute('href', plain);
    const part = link.dataset.part && without(link.dataset.part, names);
    if (part) link.dataset.part = part;
  }
  for (const field of document.querySelectorAll('input[type="hidden"]')) if (names.includes(field.name)) field.remove();
}

class BViewSize extends HTMLElement {
  #off = null;
  #hold = null;   // the title at the top of the view while the slider moves
  #name = '';

  connectedCallback() {
    const input = this.querySelector('input[type="range"]');
    if (!input) return;
    this.#off = new AbortController();
    const signal = this.#off.signal;
    this.#name = input.name;
    input.removeAttribute('name');       // the cookie carries the size: a search sent by the bar needs none in its address
    for (const b of this.querySelectorAll('[type="submit"]')) b.hidden = true;

    const resize = () => {
      this.#hold ??= topOfView();
      document.documentElement.style.setProperty('--media-size', input.value);
      for (const row of document.querySelectorAll('.media-row:not(.sized)')) row.classList.add('sized');       // a row in its own columns takes the size from the first move on
      if (!this.#hold) return;
      const { el, top } = this.#hold;
      const moved = el.getBoundingClientRect().top - top;
      if (moved) scroller(el).scrollBy({ top: moved, behavior: 'instant' });
    };
    const release = () => {
      resize();
      this.#hold = null;
      document.cookie = `${this.dataset.cookie}=${input.value}; Path=/; Max-Age=${YEAR}; SameSite=Lax${location.protocol === 'https:' ? '; Secure' : ''}`;
      clearAddresses([this.#name, this.dataset.old]);
      for (const img of document.querySelectorAll(':is(.media-card, .media-item) img[srcset]')) if (img.clientWidth) img.sizes = Math.ceil(img.clientWidth) + 'px';       // a larger cover takes the larger file
      const { action, tokenName, token } = this.dataset;
      if (action && token) fetch(action, { method: 'POST', body: new URLSearchParams({ [tokenName]: token, [this.#name]: input.value }), redirect: 'manual', credentials: 'same-origin', keepalive: true }).catch(() => {});
    };
    input.addEventListener('input', resize, { signal });
    input.addEventListener('change', release, { signal });
  }

  disconnectedCallback() {
    this.#off?.abort();
    this.#off = this.#hold = null;
    const input = this.querySelector('input[type="range"]');
    if (input && this.#name) input.name = this.#name;
    for (const b of this.querySelectorAll('[type="submit"]')) b.hidden = false;
  }
}

customElements.define('b-viewsize', BViewSize);
