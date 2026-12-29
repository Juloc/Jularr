// The heart of a media card or row (base's MediaHeart, a small post form): with script a tap changes the heart at once, posts in the background and keeps the person where they are.
// Every heart of the same title on the page changes with it (a title may stand in several rows). Without script the form posts and the page leads back (FavoriteHeartPage).
// The words of the two states come from the page (FavoriteHearts.Script), so nothing here is in one language.
// Every change of a heart is one event, `jularr:heart` with the heart's door and its state: this module paints it, the player of the bar (listen-player.js) says its own taps with it and hears those of a page.
// A key that is no form says by data-heart-of which heart it shows.
const queues = new Map();

// "{title}" of the word is what the label of the heart says around it
const titleIn = (label, word) => {
  const [before, after = ''] = word.split('{title}');
  return label.startsWith(before) && label.endsWith(after) ? label.slice(before.length, label.length - after.length) : null;
};

const tell = (action, on) => window.dispatchEvent(new CustomEvent('jularr:heart', { detail: { action, on } }));

function paint(action, on) {
  const words = document.querySelector('[data-heart-on]');     // asked each time: the module stays while pages come and go
  for (const key of document.querySelectorAll('[data-heart-of]')) {
    if (key.dataset.heartOf !== action) continue;
    key.setAttribute('aria-pressed', String(on));
    key.toggleAttribute('data-on', on);
  }
  for (const form of document.querySelectorAll('form.media-heart')) {
    if (form.getAttribute('action') !== action) continue;
    const button = form.querySelector('button');
    const was = button.getAttribute('aria-pressed') === 'true';
    form.elements.liked.value = on ? 'false' : 'true';        // what the next tap asks for
    button.setAttribute('aria-pressed', String(on));
    if (was === on || !words) continue;
    const title = titleIn(button.getAttribute('aria-label') ?? '', was ? words.dataset.heartOn : words.dataset.heartOff);
    if (title === null) continue;
    const label = (on ? words.dataset.heartOn : words.dataset.heartOff).replace('{title}', () => title);
    button.setAttribute('aria-label', label);
    button.title = label;
  }
}

async function send(form, on, body) {
  const action = form.getAttribute('action');
  let answer;
  try {
    answer = await fetch(action, { method: 'POST', body, credentials: 'same-origin', redirect: 'manual', headers: { Accept: 'text/html' } });
  } catch {
    tell(action, !on);                                        // no connection: the heart says again what the server knows
    return;
  }
  // the door answers a saved heart with the way back, which is not followed; anything else is an answer the person has to see (signed out, the library is off): the plain post shows it.
  // Sending it twice changes nothing: the form says on or off, not "the other one".
  if (answer.type === 'opaqueredirect') return;
  tell(action, !on);
  if (form.isConnected) form.submit();
}

window.addEventListener('jularr:heart', (event) => paint(event.detail.action, event.detail.on));

document.addEventListener('submit', (event) => {
  const form = event.target;
  if (event.defaultPrevented || !(form instanceof HTMLFormElement) || !form.matches('.media-heart')) return;
  event.preventDefault();
  event.stopPropagation();                                    // a card that swaps itself (base's SwapCard) or a dialog around it would post the same form once more
  const action = form.getAttribute('action');
  const on = form.elements.liked.value === 'true';
  const body = new URLSearchParams(new FormData(form));
  body.set('quiet', '1');                                     // no toast is kept for the next page: the heart itself has said it
  tell(action, on);
  // two quick taps reach the server in their order
  queues.set(action, (queues.get(action) ?? Promise.resolve()).then(() => send(form, on, body)));
}, true);

