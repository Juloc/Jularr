import { initializeRanges, updateRangeValue } from '../../Framework/Components/Range';
import { hasNewBuild } from '../Navigation/Navigation';
import { regionSwapped } from '../Navigation/PageSwap';
import type { Frame } from './Frame';
import { readerLifetime } from './Lifetime';
import { initializeNotes } from './Notes';
import { initializeOverflow } from './Overflow';
import { initializeOriginalPages } from './OriginalPages';
import { codexBar, showCodexBar } from './Translation/CodexBar';
import { initializeRetranslation } from './Translation/Retranslate';
import { initializeViewChoice } from './ViewChoice';

// The bars and panels of the old pages. They go with those pages.
export const oldFrame: Frame = {
    chrome(reader) {
        initializeRanges(reader);
        initializePanels(reader);
        initializeReaderChrome(reader);
        initializeNotes(reader);
    },
    first: () => ({}),
    slid: updateRangeValue,
    covered: reader => reader.querySelector('[data-panel]:not([data-panel=contents]):not([hidden])') !== null,
    newVersion: html => hasNewBuild(document.documentElement.dataset.build, html),
    noted: () => undefined,
    swapped: () => regionSwapped(),
    old: {
        originalPages: initializeOriginalPages,
        textExtras(reader, translation, place, pdfPage) {
            initializeViewChoice(reader, pdfPage);
            if (translation) initializeRetranslation(reader, translation, place);
        },
        codexShow: showCodexBar,
        codexBar
    }
};

function initializePanels(reader: HTMLElement): void {
    const signal = readerLifetime();
    const openers = new Map<string, HTMLElement>();
    const disclosureState = new Map<HTMLDetailsElement, boolean>();
    const panelButtons = '[data-action], [data-reader-open-panel], [data-reader-open-settings]';
    const action = (button: HTMLElement) => button.hasAttribute('data-reader-open-settings') ? 'settings' : button.dataset.readerOpenPanel ?? button.dataset.action;
    const expanded = (name: string, open: boolean) => reader.querySelectorAll<HTMLElement>(panelButtons).forEach(button => {
        if (action(button) === name) button.setAttribute('aria-expanded', String(open));
    });
    const opener = (name: string) => {
        const preferred = openers.get(name);
        if (preferred?.getClientRects().length) return preferred;
        const canonical = reader.querySelector<HTMLElement>(`[data-action=${name}]`);
        return canonical?.getClientRects().length ? canonical : reader.querySelector<HTMLElement>('[data-action=more]');
    };
    reader.addEventListener('click', event => {
        const button = (event.target as Element).closest<HTMLElement>(panelButtons);
        if (!button || !reader.contains(button)) return;
        const name = action(button)!;
        const requested = button.dataset.readerOpenSettings ?? 'all';
        reader.querySelectorAll<HTMLElement>('[data-panel]').forEach(panel => {
            if (panel.dataset.panel === 'contents') return;
            const open = panel.dataset.panel === name && (panel.hidden === true || name === 'settings' && panel.dataset.currentGroup !== requested);
            panel.hidden = !open;
            expanded(panel.dataset.panel!, open);
            if (open) openers.set(name, button);
            if (open && name === 'settings') {
                panel.dataset.currentGroup = requested;
                if (requested !== 'all' && !disclosureState.size) panel.querySelectorAll<HTMLDetailsElement>('[data-reader-group]').forEach(group => disclosureState.set(group, group.open));
                panel.querySelectorAll<HTMLDetailsElement>('[data-reader-group]').forEach(group => {
                    group.hidden = requested !== 'all' && group.dataset.readerGroup !== requested;
                    if (requested !== 'all' && !group.hidden) group.open = true;
                    if (requested === 'all' && disclosureState.has(group)) group.open = disclosureState.get(group)!;
                });
                if (requested === 'all') disclosureState.clear();
            }
        });
        if (name === 'contents') {
            reader.dataset.contents = reader.dataset.contents === 'false' ? 'true' : 'false';
            button.setAttribute('aria-expanded', String(reader.dataset.contents === 'true'));
            if (reader.dataset.contents === 'true') openers.set(name, button);
        } else {
            reader.dataset.contents = 'false';
            reader.querySelector('[data-action=contents]')?.setAttribute('aria-expanded', 'false');
        }
    });
    reader.dataset.contents = 'false';
    const topbar = reader.querySelector<HTMLElement>('.reader__top')!;
    const identity = reader.querySelector<HTMLElement>('.reader__identity')!;
    const headerSize = new ResizeObserver(() => reader.style.setProperty('--reader-header-height', `${topbar.getBoundingClientRect().height || identity.getBoundingClientRect().height}px`));
    headerSize.observe(topbar);
    headerSize.observe(identity);
    reader.querySelector<HTMLButtonElement>('[data-action=contents]')?.setAttribute('aria-expanded', reader.dataset.contents);
    reader.querySelector<HTMLElement>('[data-panel=contents]')?.removeAttribute('hidden');
    const closePanels = (event: KeyboardEvent) => {
        if (event.key !== 'Escape') return;
        const trigger = reader.dataset.contents === 'true' ? 'contents'
            : reader.querySelector<HTMLElement>('[data-panel]:not([data-panel=contents]):not([hidden])')?.dataset.panel;
        if (trigger) {
            event.preventDefault();
            opener(trigger)?.focus({ preventScroll: true });
        }
        reader.dataset.contents = 'false';
        reader.querySelectorAll<HTMLElement>('[data-panel]:not([data-panel=contents])').forEach(panel => panel.hidden = true);
        reader.querySelectorAll(panelButtons).forEach(button => button.setAttribute('aria-expanded', 'false'));
    };
    reader.addEventListener('keydown', closePanels);
    // A click on a panel's text leaves the focus on the page around the reader; Escape closes the panel there too.
    document.addEventListener('keydown', event => { if (!reader.contains(event.target as Node)) closePanels(event); }, { signal });
    reader.querySelectorAll<HTMLButtonElement>('[data-reader-close]').forEach(button => button.addEventListener('click', () => {
        if (button.dataset.readerClose === 'contents') reader.dataset.contents = 'false';
        else reader.querySelector<HTMLElement>(`[data-panel=${button.dataset.readerClose}]`)!.hidden = true;
        const name = button.dataset.readerClose!;
        const trigger = opener(name);
        expanded(name, false);
        trigger?.focus({ preventScroll: true });
    }));
}


// Transient chrome only: the same frame/content and canonical locator survive every view.
function initializeReaderChrome(reader: HTMLElement): void {
    const top = reader.querySelector<HTMLElement>('.reader__top')!;
    const footer = reader.querySelector<HTMLElement>('.reader__footer')!;
    const theater = reader.querySelector<HTMLButtonElement>('[data-reader-theater]')!;
    const fullscreen = reader.querySelector<HTMLButtonElement>('[data-reader-fullscreen]')!;
    const reveal = Array.from(reader.querySelectorAll<HTMLButtonElement>('[data-reader-reveal]'));
    let previous: 'normal' | 'theater' = 'normal';
    reader.dataset.view = 'normal';
    const closePanels = (): void => {
        reader.querySelectorAll<HTMLElement>('[data-panel]:not([data-panel=contents])').forEach(panel => panel.hidden = true);
        reader.querySelectorAll('[data-action]:not([data-action=contents]), [data-reader-open-panel], [data-reader-open-settings]').forEach(button => button.setAttribute('aria-expanded', 'false'));
    };
    const chrome = (visible: boolean): void => {
        const immersive = reader.dataset.view === 'fullscreen';
        reader.dataset.chrome = visible ? 'visible' : 'hidden';
        top.inert = footer.inert = immersive && !visible;
        reveal.forEach(button => {
            button.hidden = !immersive;
            button.setAttribute('aria-expanded', String(visible));
            button.setAttribute('aria-label', (visible ? button.dataset.hideLabel : button.dataset.showLabel)!);
        });
        if (!visible) {
            closePanels();
            reader.dataset.contents = 'false';
            reader.querySelector('[data-action=contents]')?.setAttribute('aria-expanded', 'false');
            if (top.contains(document.activeElement) || footer.contains(document.activeElement)) reader.querySelector<HTMLElement>('.reader__canvas')!.focus({ preventScroll: true });
        }
    };
    const view = (value: 'normal' | 'theater' | 'fullscreen'): void => {
        const fromPanel = document.activeElement?.closest('[data-panel]');
        closePanels();
        reader.dataset.view = value;
        reader.dataset.contents = 'false';
        reader.querySelector('[data-action=contents]')?.setAttribute('aria-expanded', String(reader.dataset.contents === 'true'));
        theater.setAttribute('aria-pressed', String(value === 'theater'));
        fullscreen.setAttribute('aria-pressed', String(value === 'fullscreen'));
        reader.querySelectorAll<HTMLElement>('[data-reader-command]').forEach(button => button.setAttribute('aria-pressed', String(value === button.dataset.readerCommand)));
        chrome(value !== 'fullscreen');
        if (fromPanel) reader.querySelector<HTMLElement>('.reader__canvas')!.focus({ preventScroll: true });
    };
    const toggleTheater = async () => {
        if (reader.dataset.view === 'fullscreen') {
            previous = 'theater';
            try { await document.exitFullscreen(); }
            catch { reader.querySelector<HTMLElement>('[data-role=fullscreen-error]')?.removeAttribute('hidden'); }
        } else {
            view(reader.dataset.view === 'theater' ? 'normal' : 'theater');
        }
    };
    const toggleFullscreen = async () => {
        const failure = reader.querySelector<HTMLElement>('[data-role=fullscreen-error]');
        if (failure) failure.hidden = true;
        try {
            if (document.fullscreenElement === reader) await document.exitFullscreen();
            else {
                previous = reader.dataset.view === 'theater' ? 'theater' : 'normal';
                await reader.requestFullscreen();
            }
        } catch { if (failure) failure.hidden = false; }
    };
    theater.addEventListener('click', toggleTheater);
    fullscreen.addEventListener('click', toggleFullscreen);
    reader.addEventListener('click', event => {
        const button = (event.target as Element).closest<HTMLElement>('[data-reader-command]');
        if (!button || !reader.contains(button)) return;
        if (button.dataset.readerCommand === 'theater') void toggleTheater();
        if (button.dataset.readerCommand === 'fullscreen') void toggleFullscreen();
    });
    document.addEventListener('fullscreenchange', () => {
        if (document.fullscreenElement === reader) view('fullscreen');
        else if (reader.dataset.view === 'fullscreen') {
            view(previous);
            (fullscreen.getClientRects().length ? fullscreen : reader.querySelector<HTMLElement>('[data-action=more]') ?? reader.querySelector<HTMLElement>('.reader__canvas'))?.focus({ preventScroll: true });
        }
    }, { signal: readerLifetime() });
    reveal.forEach(button => button.addEventListener('click', () => chrome(reader.dataset.chrome !== 'visible')));
    initializeOverflow(reader);
    reader.addEventListener('keydown', event => {
        if (event.key === 'Escape' && !event.defaultPrevented && reader.dataset.view === 'fullscreen' && reader.dataset.chrome === 'visible') {
            chrome(false);
        }
    });
}
