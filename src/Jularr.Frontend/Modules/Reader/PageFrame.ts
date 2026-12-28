import { openChapter } from './ChapterNavigation';
import type { Frame } from './Frame';
import { readerLifetime } from './Lifetime';
import { initializeVoice } from './Voice';

// The bars and panels of the new page (src/Jularr.Web/Pages/Reader). The panels open and close by themselves (popover); what is left is when the bars show, what a tap on the page does, and what one chooses in the panels.
const phone = matchMedia('(max-width: 699.9px), (max-height: 520px)');
const hinted = 'jularr.reader.hinted';
const panels = '[popover]:popover-open';
let token = '';

/** Every change needs the mark the server gives with its answers; the page itself carries none. */
export async function readToken(): Promise<void> {
    token = (await fetch('/api/v1/reading/settings', { credentials: 'same-origin', headers: { Accept: 'application/json' } })).headers.get('RequestVerificationToken') ?? '';
}

export const pageFrame: Frame = {
    first: () => phone.matches ? { paging: 'flat' } : {},
    chrome(reader) {
        reader.dataset.antiforgery = token;
        reader.querySelectorAll<HTMLInputElement>('input.rng').forEach(pageFrame.slid);
        initializeBars(reader);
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
    },
    covered: reader => reader.querySelector(panels) !== null,
    newVersion: html => !html.includes(`data-program="${document.querySelector<HTMLElement>('.reader-main')?.dataset.program}"`),
    noted: reader => { reader.dataset.noted = 'true'; },
    swapped(next, previous) {
        next.dataset.bars = previous.dataset.bars;
        const side = next.querySelector('.reader__side'), before = previous.querySelector('.reader__side');
        if (side && before) side.scrollTop = before.scrollTop;
        // what was looked for shows its places right away, in the column or in the panel
        const sought = next.dataset.query && next.dataset.query !== previous.dataset.query;
        if (sought && !side?.getClientRects().length) next.querySelector<HTMLElement>('#reader-contents')?.showPopover();
        else next.querySelector<HTMLElement>('.reader__canvas')?.focus({ preventScroll: true });
    }
};

// The bars lie over the page on a phone, in full screen and where the book is to stand alone; elsewhere they have their own place and stay.
function initializeBars(reader: HTMLElement): void {
    const signal = readerLifetime();
    const canvas = reader.querySelector<HTMLElement>('.reader__canvas')!;
    const alone = () => phone.matches || reader.dataset.look === 'c' || document.fullscreenElement === reader;
    const show = (shown: boolean) => { reader.dataset.bars = shown ? 'shown' : 'hidden'; };
    let inPage = false, covered = false, idle = 0, page = reader.dataset.page;

    // The press that closes a panel closes it and does nothing else.
    reader.addEventListener('pointerdown', event => {
        const pressed = event.target as Element;
        inPage = canvas.contains(pressed);
        covered = inPage && reader.querySelector(panels) !== null;
        if (covered) event.stopPropagation();
    }, true);
    canvas.addEventListener('click', event => {
        if (covered || event.defaultPrevented || (event.target as Element).closest('a, button, input, mark') || reader.dataset.selecting === 'true' || reader.querySelector('dialog[open]') || getSelection()?.toString()) return;
        const bounds = canvas.getBoundingClientRect(), share = (event.clientX - bounds.left) / bounds.width;
        const side = share < .3 ? -1 : share > .7 ? 1 : 0;
        if (side && reader.dataset.mode === 'paged') reader.querySelector<HTMLElement>(`[data-turn="${reader.dataset.direction === 'rtl' ? -side : side}"]`)?.click();
        else if (alone()) show(reader.dataset.bars !== 'shown');
    });
    // Reading on puts them away; what is chosen in the bars does not.
    new MutationObserver(() => {
        if (reader.dataset.page === page) return;
        page = reader.dataset.page;
        if (inPage && alone()) show(false);
    }).observe(reader, { attributes: true, attributeFilter: ['data-page'] });
    canvas.addEventListener('scroll', () => { if (inPage && alone() && reader.dataset.mode === 'scroll') show(false); }, { capture: true, passive: true });
    // With a mouse they come when it moves and go when it rests.
    reader.addEventListener('pointermove', event => {
        if (event.pointerType !== 'mouse' || !alone() || event.buttons) return;
        show(true);
        window.clearTimeout(idle);
        idle = window.setTimeout(() => { if (alone() && !reader.querySelector(`${panels}, .reader__top:hover, .reader__foot:hover, .reader__tools:hover, .reader__top :focus-visible, .reader__foot :focus-visible, .reader__tools :focus-visible`)) show(false); }, 2500);
    });
    reader.addEventListener('focusin', event => { if (!canvas.contains(event.target as Node)) show(true); });
    signal.addEventListener('abort', () => window.clearTimeout(idle));
    // The first book on a phone says how to get to the keys; the first tap takes the word away for good.
    const hint = reader.querySelector<HTMLElement>('[data-role=bars-hint]');
    if (hint && phone.matches && !localStorage.getItem(hinted)) {
        hint.hidden = false;
        reader.addEventListener('pointerdown', () => { hint.hidden = true; localStorage.setItem(hinted, '1'); }, { once: true });
    }
    // the arrow keys belong to the book from the start, also after a press on an arrow
    reader.querySelectorAll('[data-turn]').forEach(key => key.addEventListener('click', () => canvas.focus({ preventScroll: true })));
    if (document.activeElement === document.body) canvas.focus({ preventScroll: true });
}

function initializeFullscreen(reader: HTMLElement): void {
    const key = reader.querySelector<HTMLButtonElement>('[data-reader-fullscreen]');
    if (!key) return;
    key.hidden = !document.fullscreenEnabled;
    const paint = () => {
        const on = document.fullscreenElement === reader;
        key.setAttribute('aria-pressed', String(on));
        if (on) reader.dataset.view = 'fullscreen'; else delete reader.dataset.view;
    };
    key.addEventListener('click', () => { void (document.fullscreenElement === reader ? document.exitFullscreen() : reader.requestFullscreen()).catch(() => undefined); });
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
        openChapter(`${location.pathname}?s=${reader.dataset.section}&b=${reader.dataset.block ?? 0}${words.length > 1 ? `&q=${encodeURIComponent(words)}` : ''}`);
    });
}

function initializeNotes(reader: HTMLElement): void {
    const panel = reader.querySelector<HTMLElement>('#reader-notes');
    if (!panel) return;
    // The list is the server's: after a change it is fetched again when it is opened.
    panel.addEventListener('beforetoggle', async event => {
        if ((event as ToggleEvent).newState !== 'open' || reader.dataset.noted !== 'true') return;
        const response = await fetch(location.href, { credentials: 'same-origin' }).catch(() => undefined);
        const fresh = response?.ok ? new DOMParser().parseFromString(await response.text(), 'text/html').querySelector('#reader-notes .reader__notes') : null;
        if (!fresh) return;
        panel.querySelector('.reader__notes')!.replaceWith(document.adoptNode(fresh));
        delete reader.dataset.noted;
    });
    panel.addEventListener('click', async event => {
        const key = (event.target as Element).closest<HTMLElement>('[data-note-delete]');
        if (!key) return;
        const response = await fetch(`${reader.dataset.annotationsUrl}/${key.dataset.noteDelete}`, { method: 'DELETE', headers: { RequestVerificationToken: token } }).catch(() => undefined);
        reader.querySelector<HTMLElement>('[data-role=save-error]')!.hidden = response?.ok === true;
        if (!response?.ok) return;
        key.closest('li')!.remove();
        reader.dispatchEvent(new CustomEvent('reader-note-removed', { detail: Number(key.dataset.noteDelete) }));
    });
}
