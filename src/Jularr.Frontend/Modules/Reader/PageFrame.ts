import { asksForBars, barStep, clickSide, Rest, type BarEvent } from './Bars';
import { openChapter, stepChapter } from './ChapterNavigation';
import { landing, pagesBefore } from './LineMath';
import { fractionInSection } from './ProgressMath';
import { flushUndo, initializeUndo, removeWithUndo } from './Undo';
import type { Frame } from './Frame';
import { codexBar, showCodexBar } from './Translation/CodexBar';
import { initializeRetranslation } from './Translation/Retranslate';
import { readerLifetime } from './Lifetime';
import { initializeVoice } from './Voice';

// The bars and panels of the new page (src/Jularr.Web/Pages/Reader). The panels open and close by themselves (popover); what is left is when the bars show (Bars.ts), what a tap on the page does, the chapter keys, and what one chooses in the panels.
const phone = matchMedia('(max-width: 699.9px), (max-height: 520px)');
const hinted = 'jularr.reader.hinted';
const pin = 'jularr.reader.pinned';
const held = 'jularr.reader.contents';
// from this width the contents may stay open beside the book
const beside = matchMedia('(min-width: 1100px) and (min-height: 521px)');
/** How far a press may move, in pixels, and still be a click. */
const Drag = 8;
const panels = '[popover]:popover-open';
let token = '';
// whether the pointer is over a bar: it stays so when another chapter takes the place of this one
let near = false;

/** Every change needs the mark the server gives with its answers; the page itself carries none. */
export async function readToken(): Promise<void> {
    token = (await fetch('/api/v1/reading/settings', { credentials: 'same-origin', headers: { Accept: 'application/json' } })).headers.get('RequestVerificationToken') ?? '';
}

export const pageFrame: Frame = {
    retranslation: initializeRetranslation,
    codexShow: showCodexBar,
    codexBar,
    first: () => phone.matches ? { paging: 'flat' } : {},
    chrome(reader) {
        reader.dataset.antiforgery = token;
        reader.querySelectorAll<HTMLInputElement>('input.rng').forEach(pageFrame.slid);
        initializeBars(reader);
        initializeLineDirection(reader);
        initializeChapterKeys(reader);
        initializeContents(reader);
        initializeSizeSteps(reader);
        initializeUndo(reader);
        initializeFullscreen(reader);
        initializeSearch(reader);
        initializeNotes(reader);
        initializeVoice(reader);
    },
    slid(input) {
        const low = Number(input.min || 0), span = Number(input.max || 100) - low;
        input.style.setProperty('--p', `${span > 0 ? (Number(input.value) - low) / span * 100 : 100}%`);
        const number = input.closest('.over-range')?.querySelector<HTMLElement>('[data-over-number]');
        if (number) number.textContent = input.value + number.dataset.overNumber;
        const size = input.name === 'Size' ? input.closest('.over-panel')?.querySelector<HTMLElement>('[data-size-value]') : undefined;
        if (size) size.textContent = `${input.value} px`;
    },
    covered: reader => reader.querySelector(panels) !== null,
    newVersion: html => !html.includes(`data-program="${document.querySelector<HTMLElement>('.reader-main')?.dataset.program}"`),
    noted: reader => { reader.dataset.noted = 'true'; },
    swapped(next, previous) {
        // what was looked for shows its places right away
        const sought = next.dataset.query && next.dataset.query !== previous.dataset.query;
        if (sought) next.querySelector<HTMLElement>('#reader-contents[popover]')?.showPopover();
        else next.querySelector<HTMLElement>('.reader__canvas')?.focus({ preventScroll: true });
    }
};

// The bars have their own room above and below the book; they show when one asks (Bars.ts).
function initializeBars(reader: HTMLElement): void {
    const signal = readerLifetime();
    const canvas = reader.querySelector<HTMLElement>('.reader__canvas')!;
    const bars = '.reader__top, .reader__foot, .reader__tools';
    const inBars = (target: EventTarget | null) => target instanceof Element && target.closest(bars) !== null;
    let clock = 0, page = reader.dataset.page, fromBars = false, covered = false;
    let pinned = localStorage.getItem(pin) === '1';
    const happened = (event: BarEvent): void => {
        const next = barStep({ shown: reader.dataset.bars === 'shown', near }, event, pinned);
        reader.dataset.bars = next.state.shown ? 'shown' : 'hidden';
        near = next.state.near;
        if (next.clock === 'keep') return;
        window.clearTimeout(clock);
        if (next.clock === 'start') clock = window.setTimeout(() => happened({ kind: 'rested', panelOpen: reader.querySelector(panels) !== null,
            keyboardInBars: reader.querySelector(`:is(${bars}) :focus-visible`) !== null }), Rest);
    };
    signal.addEventListener('abort', () => window.clearTimeout(clock));
    const pins = reader.querySelectorAll<HTMLElement>('[data-reader-pin]');
    const paintPins = (): void => pins.forEach(key => key.setAttribute('aria-pressed', String(pinned)));
    pins.forEach(key => key.addEventListener('click', () => {
        pinned = !pinned;
        if (pinned) localStorage.setItem(pin, '1'); else localStorage.removeItem(pin);
        paintPins();
        // let go, they leave the way they always do
        happened(pinned ? { kind: 'keyboard' } : { kind: 'panel-closed' });
    }));
    paintPins();
    if (pinned) reader.dataset.bars = 'shown';

    // A press that moved is a drag, which has turned the page or done nothing: the click the browser sends after it is none, not for the page and not for what lies on it.
    let press: { x: number; y: number } | undefined;
    reader.addEventListener('click', event => {
        if (!press || event.detail === 0 || Math.hypot(event.clientX - press.x, event.clientY - press.y) <= Drag) return;
        if (event.target !== reader && !canvas.contains(event.target as Node)) return;
        event.preventDefault();
        event.stopImmediatePropagation();
    }, true);
    // a picture dragged with the mouse would be carried off instead of turning the page
    canvas.addEventListener('dragstart', event => event.preventDefault());
    // The press that closes a panel closes it and does nothing else.
    reader.addEventListener('pointerdown', event => {
        press = { x: event.clientX, y: event.clientY };
        fromBars = inBars(event.target);
        covered = !fromBars && reader.querySelector(panels) !== null && canvas.contains(event.target as Node);
        if (covered) event.stopPropagation();
    }, true);
    reader.addEventListener('keydown', event => { fromBars = inBars(event.target); }, true);
    const ignored = (event: Event) => covered || event.defaultPrevented || (event.target as Element).closest('a, button, input, mark')
        || reader.dataset.selecting === 'true' || reader.querySelector('dialog[open]') || getSelection()?.toString();
    canvas.addEventListener('click', event => {
        if (ignored(event)) return;
        const bounds = canvas.getBoundingClientRect(), side = clickSide((event.clientX - bounds.left) / bounds.width);
        if (side && reader.dataset.mode === 'paged') reader.querySelector<HTMLElement>(`[data-turn="${reader.dataset.direction === 'rtl' ? -side : side}"]`)?.click();
        else happened({ kind: 'middle' });
    });
    // the room of the bars while they are away is the page's as well
    reader.addEventListener('click', event => { if (event.target === reader) happened({ kind: 'middle' }); });
    // Turning puts them away, unless it was done in them.
    new MutationObserver(() => {
        if (reader.dataset.page === page) return;
        const first = page === undefined;
        page = reader.dataset.page;
        // a chapter that is still finding its place has not been turned by anybody
        if (!first && (reader.dataset.format === 'comic' || reader.dataset.placed === 'true')) happened({ kind: 'turn', fromBars });
    }).observe(reader, { attributes: true, attributeFilter: ['data-page'] });
    canvas.addEventListener('scroll', () => { if (reader.dataset.mode === 'scroll' && !fromBars) happened({ kind: 'turn', fromBars: false }); }, { capture: true, passive: true });
    // a turn past the end of a chapter, by any way
    reader.querySelectorAll('a[data-role=previous], a[data-role=next]').forEach(way => way.addEventListener('click', () => happened({ kind: 'turn', fromBars })));
    canvas.addEventListener('wheel', () => { fromBars = false; }, { passive: true });
    document.addEventListener('pointermove', event => {
        if (event.pointerType !== 'mouse' || event.buttons) return;
        const bounds = reader.getBoundingClientRect();
        happened({ kind: 'pointer', asks: asksForBars(event.clientY - bounds.top, bounds.height) || inBars(event.target) && reader.dataset.bars === 'shown' });
    }, { signal });
    document.documentElement.addEventListener('pointerleave', event => { if (event.pointerType === 'mouse') happened({ kind: 'pointer', asks: false }); }, { signal });
    reader.addEventListener('focusin', event => {
        if (inBars(event.target) && (event.target as Element).matches(':focus-visible')) happened({ kind: 'keyboard' });
    });
    reader.addEventListener('toggle', event => {
        if ((event as ToggleEvent).newState !== 'closed' || !(event.target as Element).matches('.over-panel')) return;
        happened({ kind: 'panel-closed' });
        // the arrow keys go back to the book, unless one is going through the keys with the keyboard
        window.setTimeout(() => { if (!reader.querySelector(panels) && !document.activeElement?.matches(':focus-visible')) canvas.focus({ preventScroll: true }); });
    }, true);
    // a key pressed with the mouse gives the book its arrow keys back
    reader.addEventListener('click', event => {
        const key = (event.target as Element).closest<HTMLElement>('button');
        if (key && event.detail > 0 && !key.hasAttribute('popovertarget') && !key.closest('.over-panel')) canvas.focus({ preventScroll: true });
    });
    // The first book on a phone says how to get to the keys; the first tap takes the word away for good.
    const hint = reader.querySelector<HTMLElement>('[data-role=bars-hint]');
    if (hint && phone.matches && !localStorage.getItem(hinted)) {
        hint.hidden = false;
        reader.addEventListener('pointerdown', () => { hint.hidden = true; localStorage.setItem(hinted, '1'); }, { once: true });
    }
    if (document.activeElement === document.body) canvas.focus({ preventScroll: true });
}

// A book read from the right has its line from the right: the slider only fills from there when the element says so.
function initializeLineDirection(reader: HTMLElement): void {
    const foot = reader.querySelector<HTMLElement>('.reader__foot')!;
    const follow = () => { foot.dir = reader.dataset.direction === 'rtl' ? 'rtl' : 'ltr'; };
    new MutationObserver(follow).observe(reader, { attributes: true, attributeFilter: ['data-direction'] });
    follow();
}

// The chapter before and after: the keys at the ends of the line, and N and P.
function initializeChapterKeys(reader: HTMLElement): void {
    const go = (side: string): void => {
        const key = reader.querySelector<HTMLElement>(`[data-chapter-key=${side}]`);
        const delta = side === 'next' ? 1 : -1;
        if (reader.dataset.format !== 'comic') { stepChapter(delta); return; }
        // a book of pictures turns to the page where its file names the chapter
        if (!key || key.hasAttribute('data-off')) return;
        const seek = reader.querySelector<HTMLInputElement>('[data-role=seek] input')!, at = seek.valueAsNumber - 1;
        const starts = (JSON.parse(reader.dataset.chapters ?? '[]') as { section: number }[]).map(chapter => chapter.section).sort((a, b) => a - b);
        const to = delta > 0 ? starts.find(start => start > at) : starts.filter(start => start < at).at(-1);
        if (to === undefined) return;
        seek.value = String(to + 1);
        seek.dispatchEvent(new Event('change'));
    };
    reader.querySelectorAll<HTMLElement>('[data-chapter-key]').forEach(key => key.addEventListener('click', () => go(key.dataset.chapterKey!)));
    document.addEventListener('keydown', event => {
        const key = event.key.toLowerCase();
        if (key !== 'n' && key !== 'p' || event.altKey || event.ctrlKey || event.metaKey || event.repeat || (event.target as Element).closest('input, textarea, select, [contenteditable=true]')
            || reader.querySelector(panels)) return;
        event.preventDefault();
        go(key === 'n' ? 'next' : 'previous');
    }, { signal: readerLifetime() });
}

// The contents: tabs, and the pages the lines of the panel stand on, which only the counted book knows.
function initializeContents(reader: HTMLElement): void {
    const panel = reader.querySelector<HTMLElement>('#reader-contents');
    if (!panel) return;
    const tabs = Array.from(panel.querySelectorAll<HTMLButtonElement>('button[name=reader-tab]'));
    tabs.forEach(tab => tab.addEventListener('click', () => {
        tabs.forEach(other => other.setAttribute('aria-pressed', String(other === tab)));
        panel.querySelectorAll<HTMLElement>('[data-pane]').forEach(pane => { pane.hidden = pane.dataset.pane !== tab.value; });
    }));
    const offsets = (reader.dataset.offsets ?? '').split(',').filter(Boolean).map(Number), total = Math.max(1, Number(reader.dataset.total));
    const section = Number(reader.dataset.section);
    const fill = (): void => {
        if (reader.dataset.format === 'comic') return;
        const counts = reader.dataset.bookPageState === 'ready' ? reader.dataset.bookCounts?.split(',').map(Number) : undefined;
        panel.querySelectorAll<HTMLElement>('[data-first-page]').forEach(line => { line.textContent = counts ? String(pagesBefore(counts, Number(line.dataset.firstPage)) + 1) : ''; });
        panel.querySelectorAll<HTMLElement>('li[data-bookmark-id]').forEach(mark => {
            const at = landing({ offsets, total, counts, section, pages: Number(reader.dataset.pageCount) || 0 }, Number(mark.dataset.progression));
            mark.querySelector('[data-page-of]')!.textContent = at.page === undefined || Number(mark.dataset.section) !== at.section ? '' : `${reader.dataset.landsLabel} ${at.page}`;
        });
        const share = Number(reader.querySelector<HTMLInputElement>('[data-role=seek] input')?.value ?? 0) / 1000;
        panel.querySelector<HTMLElement>('[data-role=chapter-done]')?.style.setProperty('--done', `${Math.round(fractionInSection(offsets, total, section, share) * 100)}%`);
    };
    const shown = (): void => {
        fill();
        // the chapter one is in stands in sight, unless what was looked for stands above it
        const current = panel.querySelector<HTMLElement>('.reader__chapter-line[aria-current]'), body = panel.querySelector<HTMLElement>('.over-body');
        if (!current || !body || panel.querySelector('.reader__hit')) return;
        const at = current.getBoundingClientRect(), room = body.getBoundingClientRect();
        if (at.top < room.top || at.bottom > room.bottom) body.scrollTop += at.top - room.top - room.height / 2 + at.height / 2;
    };
    panel.addEventListener('toggle', event => { if ((event as ToggleEvent).newState === 'open') shown(); });
    new MutationObserver(fill).observe(reader, { attributes: true, attributeFilter: ['data-book-page-state'] });
    holdContents(reader, panel, shown);
}

// On a wide window the contents open at the left beside the book and stay while one reads, until their X closes them; whether they are open is remembered.
// Narrower they are the panel over the book, as every other one.
function holdContents(reader: HTMLElement, panel: HTMLElement, shown: () => void): void {
    const hold = (on: boolean): void => {
        if (on === panel.classList.contains('held')) return;
        if (on && panel.matches(':popover-open')) panel.hidePopover();
        panel.classList.toggle('held', on);
        if (on) panel.removeAttribute('popover'); else panel.setAttribute('popover', 'auto');
        panel.setAttribute('role', on ? 'complementary' : 'dialog');
        if (on) reader.dataset.contents = 'held'; else delete reader.dataset.contents;
        reader.querySelectorAll(`[popovertarget="${panel.id}"]:not(.over-head *)`).forEach(key => key.setAttribute('aria-expanded', String(on)));
        if (on) shown();
    };
    const keep = (on: boolean): void => {
        if (on) localStorage.setItem(held, '1'); else localStorage.removeItem(held);
        hold(on);
    };
    reader.addEventListener('click', event => {
        const key = (event.target as Element).closest<HTMLElement>(`[popovertarget="${panel.id}"]`);
        if (!key || !beside.matches) return;
        event.preventDefault();
        keep(!key.closest('.over-head') && !panel.classList.contains('held'));
        // the arrow keys go on turning the book beside it
        if (event.detail > 0) reader.querySelector<HTMLElement>('.reader__canvas')!.focus({ preventScroll: true });
    });
    const follow = (): void => hold(beside.matches && localStorage.getItem(held) === '1');
    beside.addEventListener('change', follow, { signal: readerLifetime() });
    follow();
}

// A- and A+ move the one field that holds the size.
function initializeSizeSteps(reader: HTMLElement): void {
    const field = reader.querySelector<HTMLInputElement>('input[name=Size]');
    if (!field) return;
    reader.querySelectorAll<HTMLElement>('[data-size-step]').forEach(key => key.addEventListener('click', () => {
        const before = field.value;
        field.stepUp(Number(key.dataset.sizeStep));
        if (field.value !== before) field.dispatchEvent(new Event('input', { bubbles: true }));
    }));
}

function initializeFullscreen(reader: HTMLElement): void {
    const keys = Array.from(reader.querySelectorAll<HTMLButtonElement>('[data-reader-fullscreen]'));
    keys.forEach(key => { key.hidden = !document.fullscreenEnabled; });
    const paint = () => {
        const on = document.fullscreenElement === reader;
        keys.forEach(key => key.setAttribute('aria-pressed', String(on)));
        if (on) reader.dataset.view = 'fullscreen'; else delete reader.dataset.view;
    };
    keys.forEach(key => key.addEventListener('click', () => { void (document.fullscreenElement === reader ? document.exitFullscreen() : reader.requestFullscreen()).catch(() => undefined); }));
    document.addEventListener('fullscreenchange', paint, { signal: readerLifetime() });
    paint();
}

// Looking for words keeps the place in the book: the page comes again with the places where they stand.
function initializeSearch(reader: HTMLElement): void {
    reader.addEventListener('submit', event => {
        const form = event.target as HTMLFormElement;
        if (!form.matches('.reader__search')) return;
        event.preventDefault();
        const words = String(new FormData(form).get('q') ?? '').trim();
        flushUndo();
        openChapter(`${location.pathname}?s=${reader.dataset.section}&b=${reader.dataset.block ?? 0}${words.length > 1 ? `&q=${encodeURIComponent(words)}` : ''}`);
    });
}

function initializeNotes(reader: HTMLElement): void {
    const panel = reader.querySelector<HTMLElement>('#reader-contents');
    if (!panel?.querySelector('[data-role=note-list]')) return;
    // The list is the server's: after a change it is fetched again when it is opened.
    const again = async (): Promise<void> => {
        if (reader.dataset.noted !== 'true') return;
        const response = await fetch(location.href, { credentials: 'same-origin' }).catch(() => undefined);
        const fresh = response?.ok ? new DOMParser().parseFromString(await response.text(), 'text/html').querySelector('[data-role=note-list]') : null;
        if (!fresh) return;
        panel.querySelector('[data-role=note-list]')!.replaceWith(document.adoptNode(fresh));
        delete reader.dataset.noted;
    };
    panel.addEventListener('beforetoggle', event => { if ((event as ToggleEvent).newState === 'open') void again(); });
    new MutationObserver(() => { if (panel.classList.contains('held')) void again(); }).observe(reader, { attributes: true, attributeFilter: ['data-noted'] });
    panel.addEventListener('click', async event => {
        const key = (event.target as Element).closest<HTMLElement>('[data-note-delete]');
        if (!key) return;
        const line = key.closest<HTMLElement>('li')!, id = Number(key.dataset.noteDelete);
        // the passage keeps its colour until the note is really gone
        const remove = async () => {
            const response = await fetch(`${reader.dataset.annotationsUrl}/${id}`, { method: 'DELETE', keepalive: true, headers: { RequestVerificationToken: token } }).catch(() => undefined);
            reader.querySelector<HTMLElement>('[data-role=save-error]')!.hidden = response?.ok === true;
            if (response?.ok) reader.dispatchEvent(new CustomEvent('reader-note-removed', { detail: id }));
            return response?.ok === true;
        };
        removeWithUndo(reader, line, remove, () => undefined);
    });
}
