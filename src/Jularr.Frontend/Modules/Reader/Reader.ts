import { progressReporter } from '../Tracking/Progress';
import { findings, highlights } from './highlights';
import { initializeReaderMenu } from './ReaderMenu';
import { modelName, translator } from './Translation/translation';
import { initializeRetranslation } from './Translation/Retranslate';
import { createTranslationWorker } from './Translation/worker';
import { frame, useFrame, type Frame } from './Frame';
import { initializeReaderSettings } from './Settings';
import { initializePaperPages } from './PaperPages';
import { initializeComicPages } from './ComicPages';
import { initializeReadAloud } from './Speech';
import { initializeFigures } from './Figures';
import { initializeBookmarks } from './bookmarks';
import { initializeOriginalPages } from './OriginalPages';
import { initializeViewChoice } from './ViewChoice';
import { initializeProgressBar } from './ProgressBar';
import { endReaderLifetime, readerLifetime } from './Lifetime';
import { handleChapters, handleSteps } from './ChapterNavigation';
import { flushUndo } from './Undo';
import { awake } from '../Playback/MediaFocus';
import { leavesByHistory } from './BackTarget';

// Starts the book on this page inside the bars and panels it has here.
export function run(frame: Frame): void {
    useFrame(frame);
    const first = document.querySelector<HTMLElement>('.reader');
    if (!first) return;
    start(first);
    if (!first.dataset.format && first.querySelector('[data-role=content]')) openChaptersInPlace(location.pathname);
}

// The address a reader opens at: the page's own, or the chapter it is about to show in place.
function start(reader: HTMLElement, address = new URL(location.href)): void {
    // An open book keeps the screen on, with or without read aloud, as long as the profile allows it.
    awake.hold('reader');
    readerLifetime().addEventListener('abort', () => awake.drop('reader'));
    // Back leaves the book one step, to where the reader came from; the link to the title's details stays for a book that was opened without such a page.
    reader.addEventListener('click', event => {
        const back = (event.target as Element | null)?.closest?.<HTMLAnchorElement>('[data-reader-back]');
        if (!back || event.defaultPrevented || event.button !== 0 || event.metaKey || event.ctrlKey || event.shiftKey || event.altKey) return;
        const navigation = (window as unknown as { navigation?: { entries(): { url: string | null }[]; currentEntry: { index: number } } }).navigation;
        const previous = navigation ? navigation.entries()[navigation.currentEntry.index - 1]?.url ?? null : undefined;
        if (!leavesByHistory({ previous, length: history.length, referrer: document.referrer, origin: location.origin })) return;
        event.preventDefault();
        history.back();
    });
    // The arrows beside the page press the bar's page buttons, which every book format already handles.
    reader.addEventListener('click', event => {
        const side = (event.target as Element | null)?.closest?.<HTMLElement>('[data-side-turn]');
        if (side) reader.querySelector<HTMLButtonElement>(`[data-role=turn-tools] [data-turn="${side.dataset.sideTurn}"]`)?.click();
    });
    if (reader.dataset.format === 'pages') initializeOriginalPages(reader);
    else if (reader.dataset.format === 'comic') {
        initializeComicPages(reader);
        initializeReaderMenu(reader);
    }
    else if (reader.querySelector('[data-role=content]')) initializeText(reader, address);
}

// Another chapter of this book opens in place: its reader is built hidden behind the current one and takes its place once the
// book view has decided, so the page neither reloads nor flashes. Until then the chapter one is in stays, and what is pressed meanwhile counts after it.
// The chapters before and after are fetched ahead. Whatever cannot open this way loads as a page.
function openChaptersInPlace(book: string): void {
    let asked: { address: string; push: boolean } | undefined;
    // the chapter that is being opened or asked for, while one is
    let heading: number | undefined;
    let busy = false, owed = 0;
    const ahead = new Map<string, Promise<string | undefined>>();
    const sameBook = (address: string) => {
        const url = new URL(address, location.href);
        return url.origin === location.origin && url.pathname === book;
    };
    const fetched = async (url: URL): Promise<string | undefined> => {
        const response = await fetch(url, { credentials: 'same-origin', headers: { Accept: 'text/html' } });
        const html = await response.text();
        return response.ok && new URL(response.url).pathname === url.pathname ? html : undefined;
    };
    // A chapter's page is the same however one comes to it; a search is not kept.
    const chapterOf = (url: URL) => url.searchParams.has('q') ? null : url.searchParams.get('s');
    const prepare = (reader: HTMLElement): void => {
        const at = Number(reader.dataset.section), count = Number(reader.dataset.sections);
        for (const section of [at + 1, at - 1]) {
            const key = String(section);
            if (section >= 0 && section < count && !ahead.has(key)) ahead.set(key, fetched(new URL(`${book}?s=${key}`, location.href)).catch(() => undefined));
        }
        for (const key of ahead.keys()) if (Math.abs(Number(key) - at) > 1) ahead.delete(key);
    };
    // What was changed beside the book (a mark, a setting) is not in a page fetched before.
    let later = 0;
    const forget = (): void => {
        ahead.clear();
        window.clearTimeout(later);
        later = window.setTimeout(() => { const reader = document.querySelector<HTMLElement>('.reader'); if (reader && !busy) prepare(reader); }, 2500);
    };
    for (const name of ['input', 'change']) document.addEventListener(name, forget, true);
    document.addEventListener('click', event => {
        if ((event.target as Element).closest('.over-panel, .reader__tools, [data-role=toolbar], [data-role=popover], [data-role=undo]')) forget();
    }, true);
    const ready = (reader: HTMLElement) => new Promise<void>(resolve => {
        const started = performance.now();
        const check = () => {
            // Shown once the book view has decided and the chapter stands where it was asked to open, never on its first page first.
            const decided = (reader.dataset.mode !== 'paged' || reader.dataset.bookReady !== undefined) && reader.dataset.placed === 'true';
            if (decided || performance.now() - started > 6000) window.setTimeout(resolve, 50);
            else window.setTimeout(check, 16);
        };
        check();
    });
    const show = async (address: string, push: boolean): Promise<void> => {
        const url = new URL(address, location.href);
        try {
            flushUndo();
            const key = chapterOf(url);
            const html = (key === null ? undefined : await ahead.get(key)) ?? await fetched(url);
            if (html === undefined || frame().newVersion(html)) throw new Error('Not a chapter of this book.');
            const page = new DOMParser().parseFromString(html, 'text/html');
            const next = page.querySelector<HTMLElement>('.reader');
            const current = document.querySelector<HTMLElement>('.reader');
            if (!current || !next || next.dataset.format || !next.querySelector('[data-role=content]')) throw new Error('Not a text chapter.');
            // another chapter was asked for while this one came
            if (asked) return;
            const fullscreen = document.fullscreenElement === current;
            const box = current.getBoundingClientRect();
            const incoming = document.adoptNode(next);
            incoming.dataset.bars = current.dataset.bars ?? 'hidden';
            // Transparent, not invisible: the book prints only text that is visible.
            Object.assign(incoming.style, { opacity: '0', pointerEvents: 'none' });
            // The current reader stays on screen, out of the flow, while the next one lays out in its place.
            Object.assign(current.style, { position: 'fixed', left: `${box.left}px`, top: `${box.top}px`, width: `${box.width}px`, height: `${box.height}px` });
            current.before(incoming);
            endReaderLifetime();
            start(incoming, url);
            await ready(incoming);
            // The address changes with what is shown: never while two readers stand on the page.
            current.remove();
            Object.assign(incoming.style, { opacity: '', pointerEvents: '' });
            // A chapter replaces the entry of the book instead of adding one, so Back leaves the book in one step.
            // Where in the chapter is the saved position's to say after a reload, not the address's.
            url.searchParams.delete('f');
            if (push) history.replaceState({ readerChapter: true }, '', url);
            document.title = page.title;
            frame().swapped(incoming, current);
            prepare(incoming);
            if (fullscreen) await incoming.requestFullscreen().catch(() => undefined);
        } catch {
            location.assign(url);
        }
    };
    const open = async (address: string, push: boolean): Promise<void> => {
        const section = new URL(address, location.href).searchParams.get('s');
        heading = section === null ? undefined : Number(section);
        asked = { address, push };
        if (busy) return;
        busy = true;
        while (asked) {
            const job: { address: string; push: boolean } = asked;
            asked = undefined;
            await show(job.address, job.push);
        }
        busy = false;
        heading = undefined;
        // the turns that were pressed meanwhile
        const turns = owed;
        owed = 0;
        for (let turn = 0; turn < Math.abs(turns); turn++) document.querySelector<HTMLElement>(`.reader [data-turn="${Math.sign(turns)}"]`)?.click();
    };
    const hold = (event: Event, delta: number): void => {
        owed += delta;
        event.preventDefault();
        event.stopImmediatePropagation();
    };
    window.addEventListener('click', event => {
        const key = busy ? (event.target as Element).closest<HTMLElement>('[data-turn]') : null;
        if (key) hold(event, Number(key.dataset.turn));
    }, true);
    window.addEventListener('keydown', event => {
        if (!busy || event.altKey || event.ctrlKey || event.metaKey || event.shiftKey) return;
        const rtl = document.querySelector<HTMLElement>('.reader')?.dataset.direction === 'rtl';
        const delta = event.key === 'PageDown' ? 1 : event.key === 'PageUp' ? -1 : event.key === 'ArrowRight' ? rtl ? -1 : 1 : event.key === 'ArrowLeft' ? rtl ? 1 : -1 : 0;
        if (delta) hold(event, delta);
    }, true);
    handleChapters(address => { if (sameBook(address)) void open(address, true); else location.assign(address); });
    handleSteps(delta => {
        const reader = document.querySelector<HTMLElement>('.reader')!;
        const from = heading ?? Number(reader.dataset.section);
        const to = Math.max(0, Math.min(Number(reader.dataset.sections) - 1, from + delta));
        if (to !== from) { owed = 0; void open(`${book}?s=${to}&f=0`, true); }
    });
    document.addEventListener('click', event => {
        const link = (event.target as Element | null)?.closest?.<HTMLAnchorElement>('a[href]');
        if (!link || event.defaultPrevented || event.button !== 0 || event.metaKey || event.ctrlKey || event.shiftKey || event.altKey) return;
        if (link.target && link.target !== '_self' || link.hasAttribute('download') || !sameBook(link.href)) return;
        if (!document.querySelector('.reader')?.contains(link)) return;
        const url = new URL(link.href);
        // A place in this very chapter is not another chapter.
        if (url.search === location.search && url.hash) return;
        event.preventDefault();
        link.closest<HTMLElement>('.over-panel[popover]')?.hidePopover();
        void open(link.href, true);
    });
    // Back and Forward between chapters are the reader's own; the app navigation must not restore an old copy of the page.
    document.addEventListener('htmx:before:history:restore', event => { if (location.pathname === book) event.preventDefault(); });
    window.addEventListener('popstate', () => { if (location.pathname === book) void open(location.href, false); });
    const first = document.querySelector<HTMLElement>('.reader');
    if (first) window.setTimeout(() => prepare(first), 1000);
}

// The page of the PDF a block stands on: its own anchor, the nearest one before it, or where its section begins; none for a book that is no PDF.
function pdfPageOf(block: HTMLElement | undefined, reader: HTMLElement): number | null {
    for (let element: Element | null = block ?? null; element; element = element.previousElementSibling) {
        const page = Number((element as HTMLElement).dataset.pdfPage ?? (element as HTMLElement).dataset.page);
        if (Number.isInteger(page) && page >= 1) return page;
    }
    const from = Number(reader.dataset.pdfFrom);
    return Number.isInteger(from) && from >= 1 ? from : null;
}

function initializeText(reader: HTMLElement, address: URL): void {
    const content = reader.querySelector<HTMLElement>('[data-role=content]')!;
    const section = Number(reader.dataset.section);
    const blocks = Math.max(1, Number(reader.dataset.blocks));
    const before = Number(reader.dataset.before);
    const characters = Number(reader.dataset.characters);
    const total = Math.max(1, Number(reader.dataset.total));
    const sections = Number(reader.dataset.sections);
    const signal = readerLifetime();
    let timer = 0;
    let paging: ReturnType<typeof initializePaperPages> | undefined;
    let progress = before / total;
    let marks: ReturnType<typeof initializeBookmarks> | undefined;
    let bar: ReturnType<typeof initializeProgressBar> | undefined;
    const settings = initializeReaderSettings(reader, () => paging?.layout());
    const save = progressReporter(reader.dataset.progressUrl!, reader.dataset.antiforgery!, failed => {
        const feedback = reader.querySelector<HTMLElement>('[data-role=save-error]');
        if (feedback) feedback.hidden = !failed;
    });
    const markings = highlights(reader, content, section);
    const found = reader.dataset.query ? findings(content, reader.dataset.query) : undefined;
    initializeFigures(reader, content);
    let translation: ReturnType<typeof translator> | undefined;
    let moving = 0;
    // A page turn or a scroll moves Mozilla's emergency window along, once per frame.
    const moved = () => { cancelAnimationFrame(moving); moving = requestAnimationFrame(() => translation?.moved()); };
    paging = initializePaperPages(reader, content, settings, () => report(false), () => { bar?.refresh(); moved(); });
    bar = initializeProgressBar(reader, { seek: share => paging!.seek(share), share: () => paging!.share() });
    paging.layout();
    marks = initializeBookmarks(reader, () => {
        // a bookmark is known by the first words of its page
        let block: Element | null | undefined = paging!.current();
        // a heading is the chapter's name, which the bookmark says anyway
        while (block?.matches('h1, h2, h3, h4, h5, h6') && block.nextElementSibling) block = block.nextElementSibling;
        const words = block?.textContent?.replace(/\s+/g, ' ').trim() ?? '';
        return { section, block: Number(paging!.current()?.dataset.b ?? 0), progression: progress, shows: paging!.shows,
            // the old page's list names the chapter alone
            title: (!reader.querySelector('template[data-role=bookmark-row]') ? reader.querySelector('.reader__chapter .truncated__text')?.textContent?.trim()
                : words.length > 90 ? words.slice(0, 90).replace(/\s\S*$/, '') + ' …' : words) || null };
    });
    initializeReadAloud(reader, content, range => paging!.reveal(range), () => paging!.current());
    initializeReaderMenu(reader, { content, marks: markings, first: () => paging!.current() });

    initializeViewChoice(reader, () => pdfPageOf(paging!.current(), reader));
    const query = address.searchParams;
    const requested = query.get('b') ?? reader.dataset.startBlock ?? null;
    const fraction = query.has('f') ? Number(query.get('f')) : NaN;
    const match = /^s(\d+)\/b(\d+)$/.exec(reader.dataset.locator ?? '');
    const block = requested && /^\d+$/.test(requested) ? requested : match && Number(match[1]) === section ? match[2] : null;
    const placed = () => requestAnimationFrame(() => { reader.dataset.placed = 'true'; });
    requestAnimationFrame(() => {
        const target = address.hash ? document.getElementById(decodeURIComponent(address.hash.slice(1)))
            : requested === null && found ? found : block !== null ? content.querySelector<HTMLElement>(`[data-b="${block}"]`) : null;
        if (target && content.contains(target)) paging!.reveal(target);
        if (!Number.isFinite(fraction)) placed();
    });
    // The progress slider sends a share of the chapter, which is a page the same way as its own seek, once the fonts have settled the pages.
    if (Number.isFinite(fraction)) void document.fonts.ready.then(() => requestAnimationFrame(() => requestAnimationFrame(() => { paging!.seek(Math.min(1, Math.max(0, fraction))); placed(); })));

    // Existing translation and annotation services remain the only data owners.
    translation = reader.dataset.localTranslationUrl ? translator(reader, content, createTranslationWorker, () => paging!.ahead()) : undefined;
    const translate = translation?.choose;
    if (translation) initializeRetranslation(reader, translation, () => paging!.current());
    const localModel = reader.dataset.localModel || reader.dataset.codexModel;
    const provider = reader.querySelector<HTMLElement>('[data-translation-provider]');
    const showProvider = () => {
        if (!provider) return;
        const language = reader.dataset.readingLanguage ?? 'original';
        provider.textContent = language === 'original' ? (reader.dataset.providerOriginalLabel ?? '')
            : reader.dataset.translationEngine === 'gemma'
                ? (reader.dataset.providerLocalLabel ?? 'TranslateGemma') + ' · ' + modelName(localModel ?? '')
                : reader.dataset.providerBrowserLabel ?? 'Mozilla/Bergamot';
    };
    let reading = reader.dataset.readingLanguage ?? 'original';
    const choices = Array.from(reader.querySelectorAll<HTMLButtonElement>('[data-language-choice]'));
    let savingLanguage = false;
    choices.forEach(button => button.addEventListener('click', async () => {
        if (savingLanguage) return;
        const next = button.dataset.languageChoice!;
        if (next === reading) return;
        savingLanguage = true;
        choices.forEach(choice => choice.disabled = true);
        const panel = reader.querySelector<HTMLElement>('[data-panel=language]');
        panel?.setAttribute('aria-busy', 'true');
        const feedback = reader.querySelector<HTMLElement>('[data-role=translation-status]');
        if (feedback) {
            feedback.textContent = reader.dataset.languageSavingLabel ?? '';
            delete feedback.dataset.tone;
            feedback.classList.remove('danger');
            feedback.hidden = false;
        }
        try {
            const response = await fetch(reader.dataset.languageUrl!, {
                method: 'PUT', credentials: 'same-origin',
                headers: { 'Content-Type': 'application/json', RequestVerificationToken: reader.dataset.antiforgery! },
                body: JSON.stringify({ readingLanguage: next })
            });
            if (!response.ok) throw new Error('Language preference was not saved.');
            reading = next;
            reader.dataset.readingLanguage = next;
            choices.forEach(choice => choice.setAttribute('aria-pressed', String(choice === button)));
            showProvider();
            if (translate) void translate(next === 'original' ? '' : next);
            else if (feedback) feedback.hidden = true;
        } catch {
            if (feedback) {
                feedback.textContent = reader.dataset.translationFailedLabel ?? '';
                feedback.dataset.tone = 'danger';
                feedback.classList.add('danger');
                feedback.hidden = false;
            }
        } finally {
            savingLanguage = false;
            choices.forEach(choice => choice.disabled = false);
            panel?.removeAttribute('aria-busy');
        }
    }));

    showProvider();
    // Each chapter is a new document. Honor the persisted reading language on
    // initial load too; previously only clicking a language started translation,
    // so chapter navigation silently showed the original English text.
    if (translate && reading !== 'original') void translate(reading);

    content.addEventListener('scroll', schedule, { passive: true });
    reader.querySelector('.reader__canvas')!.addEventListener('wheel', schedule, { passive: true });
    reader.addEventListener('click', event => {
        if ((event.target as Element).closest('a[href]')) report(true);
    });
    window.addEventListener('pagehide', () => report(true), { signal });
    document.addEventListener('visibilitychange', () => { if (document.hidden) report(true); }, { signal });
    // Opening another chapter in place leaves this one as a page would: its place is saved once, then it stays silent.
    signal.addEventListener('abort', () => { window.clearTimeout(timer); report(true); });
    function schedule(): void {
        window.clearTimeout(timer);
        if (signal.aborted) return;
        timer = window.setTimeout(() => report(false), 1500);
    }
    function report(leaving: boolean): void {
        if (signal.aborted && !leaving) return;
        const block = Number(paging?.current()?.dataset.b ?? 0);
        reader.dataset.block = String(block);
        const atEnd = settings.mode === 'paged' ? paging?.end() : content.scrollTop + content.clientHeight >= content.scrollHeight - 4;
        const completed = section === sections - 1 && Boolean(atEnd);
        const progression = completed ? 1 : Math.min(1, (before + characters * (block / blocks)) / total);
        progress = progression;
        // A reader that is leaving for another chapter only saves; its slider keeps showing where the reader asked to go.
        if (!signal.aborted) { marks?.refresh(); bar?.refresh(); }
        save({ locator: `s${section}/b${block}`, progression: Number(progression.toFixed(4)), isCompleted: completed }, leaving);
    }
}
