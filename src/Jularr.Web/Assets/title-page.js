// The size slider over the episodes of a title: one property of the list moves all its tiles while it is dragged; when it is let go the size is kept on this device and with the account.
const SLIDER = '.episode-size input[type="range"]';
let frame = 0, hold = null;

const lists = () => document.querySelectorAll('.episode-sized');

function apply(value) {
  frame = 0;
  const room = value < 15 ? 0 : value < 40 ? 1 : value < 70 ? 2 : 3;      // as SizedEpisodes writes it
  for (const list of lists()) {
    list.style.setProperty('--episode-size', value);
    for (let i = 0; i < 4; i++) list.classList.toggle('room-' + i, i === room);
  }
  if (!hold) return;
  const moved = hold.el.getBoundingClientRect().top - hold.top;      // the episode at the top of the window stays there
  if (moved) hold.box.scrollBy({ top: moved, behavior: 'instant' });
}

function top() {
  for (const el of document.querySelectorAll('.episode-sized .episode-grid > li')) {
    const r = el.getBoundingClientRect();
    if (r.bottom <= 0) continue;
    if (r.top >= 0) return null;      // the start of the list is in sight: nothing above it moves
    let box = el.parentElement;
    while (box && box !== document.body && !(box.scrollHeight > box.clientHeight && /auto|scroll/.test(getComputedStyle(box).overflowY))) box = box.parentElement;
    return { el, top: r.top, box: box && box !== document.body ? box : window };
  }
  return null;
}

document.addEventListener('input', (event) => {
  if (!(event.target instanceof Element) || !event.target.matches(SLIDER)) return;
  hold ??= top();
  event.target.style.setProperty('--p', event.target.value + '%');      // the filled part of the bar
  if (!frame) frame = requestAnimationFrame(() => apply(event.target.value));
});

document.addEventListener('change', (event) => {
  if (!(event.target instanceof Element) || !event.target.matches(SLIDER)) return;
  cancelAnimationFrame(frame);
  const { value } = event.target, { cookie, action, tokenName, token } = event.target.closest('.episode-size').dataset;
  event.target.style.setProperty('--p', value + '%');
  apply(value);
  hold = null;
  document.cookie = `${cookie}=${value}; Path=/; Max-Age=31536000; SameSite=Lax${location.protocol === 'https:' ? '; Secure' : ''}`;
  if (token) fetch(action, { method: 'POST', body: new URLSearchParams({ [tokenName]: token, episodes: value }), redirect: 'manual', credentials: 'same-origin', keepalive: true }).catch(() => {});
});
