// Stopgap for base ReleaseCalendar/MediaCard: a "continue" card whose line does not fit ("S1 · F3 · noch 14 Min.") shows the unit on one line and what is left on the next, instead of cutting it.
// Without script the card keeps base's one line.
const widths = new WeakMap();

function fit(line) {
  const span = line.lastElementChild;
  const whole = (span.dataset.whole ??= span.textContent);
  span.classList.remove('broken');
  span.textContent = whole;
  if (span.scrollWidth <= span.clientWidth) return;
  // the last " · " parts the unit from what is left; a number never stands without its word ("1 Std.", "14 Min.")
  const at = whole.lastIndexOf(' · ');
  const keep = (text) => text.replace(/(\d) (?=\D)/g, '$1\u00a0');
  span.textContent = at < 0 ? keep(whole) : whole.slice(0, at) + '\n' + keep(whole.slice(at + 3));
  span.classList.add('broken');
}

const watch = new ResizeObserver((entries) => {
  for (const { target, contentRect } of entries) {
    // only a new width asks again: breaking the line changes the height
    if (!contentRect.width || widths.get(target) === contentRect.width) continue;
    widths.set(target, contentRect.width);
    fit(target);
  }
});

for (const line of document.querySelectorAll('.media-said')) watch.observe(line);
