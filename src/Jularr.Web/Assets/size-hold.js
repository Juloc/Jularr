// The size of the cards is CSS alone (media-cards.css). While the slider is held only that moves: the arrows of the rows are measured and further titles are read when it is let go.
const SLIDER = 'b-viewsize input[type="range"]';
let held = false;

function hold(on) {
  if (held === on) return;
  held = on;
  for (const arrows of document.querySelectorAll('b-rowscroll')) on ? arrows.disconnectedCallback() : arrows.connectedCallback();
  for (const pager of document.querySelectorAll('b-pager')) pager.hidden = on;
}

addEventListener('pointerdown', (event) => { if (event.target instanceof Element && event.target.matches(SLIDER)) hold(true); });
for (const type of ['pointerup', 'pointercancel']) addEventListener(type, () => hold(false));
