import { contrast } from '../Appearance/Palette';
import { frame } from './Frame';
import { readerLifetime } from './Lifetime';

export interface ReaderSettings {
    size: number;
    spacing: number;
    paragraph: number;
    font: 'serif' | 'sans';
    width: number;
    marginTop: number;
    marginBottom: number;
    marginInner: number;
    marginOuter: number;
    indent: boolean;
    hyphenation: boolean;
    illustrations: boolean;
    mode: 'paged' | 'scroll';
    layout: 'auto' | 'single' | 'spread';
    direction: 'ltr' | 'rtl';
    surface: 'paper' | 'clean';
    binding: 'soft' | 'hard';
    colour: string;
    /** The colour of the cover of a bound book. */
    cover: string;
    paging: 'flat' | 'book';
    preset: 'book' | 'novel' | 'manga';
    fit: 'page' | 'width';
}

const Key = 'jularr.reader';
export function readerSettings(value: unknown, rtl = false): ReaderSettings {
    const stored = value && typeof value === 'object' ? value as Partial<ReaderSettings> & { theme?: unknown; animation?: unknown } : {};
    const number = (value: unknown, minimum: number, maximum: number, fallback: number) =>
        typeof value === 'number' && Number.isFinite(value) ? Math.min(maximum, Math.max(minimum, value)) : fallback;
    return {
        // Existing reader sizes were rem; keep that device preference when opening the new controls.
        size: number(typeof stored.size === 'number' && stored.size > 0 && stored.size <= 3 ? Math.round(stored.size * 16) : stored.size, 14, 40, 20),
        spacing: number(stored.spacing, 120, 220, 165),
        paragraph: number(stored.paragraph, 0, 200, 100),
        font: stored.font === 'sans' ? 'sans' : 'serif',
        width: number(stored.width, 40, 90, 68),
        marginTop: number(stored.marginTop, 0, 20, 6),
        marginBottom: number(stored.marginBottom, 0, 20, 6),
        marginInner: number(stored.marginInner, 0, 20, 8),
        marginOuter: number(stored.marginOuter, 0, 20, 7),
        indent: stored.indent === true,
        hyphenation: stored.hyphenation !== false,
        illustrations: stored.illustrations !== false,
        mode: stored.mode === 'scroll' ? 'scroll' : 'paged',
        layout: stored.layout === 'single' || stored.layout === 'spread' ? stored.layout : 'auto',
        direction: stored.direction === 'ltr' || stored.direction === 'rtl' ? stored.direction : rtl ? 'rtl' : 'ltr',
        surface: stored.surface === 'clean' ? 'clean' : 'paper',
        binding: stored.binding === 'hard' ? 'hard' : 'soft',
        colour: typeof stored.colour === 'string' && /^#[a-f\d]{6}$/i.test(stored.colour) ? stored.colour
            : stored.theme === 'dark' ? '#141414' : stored.theme === 'sepia' ? '#f4ecd8' : '#f7f3ec',
        cover: typeof stored.cover === 'string' && /^#[a-f\d]{6}$/i.test(stored.cover) ? stored.cover : '#84b6cb',
        // Flat pages or the book view; a device that had turned the page animation off reads flat.
        paging: stored.paging === 'flat' || stored.paging === 'book' ? stored.paging : stored.animation === 'off' ? 'flat' : 'book',
        preset: stored.preset === 'novel' || stored.preset === 'manga' ? stored.preset : 'book',
        fit: stored.fit === 'width' ? 'width' : 'page'
    };
}

// What the profile keeps for every device: the look of the text. The rest of the settings stays with the device.
const ProfileKeys: (keyof ReaderSettings)[] = ['font', 'size', 'spacing', 'paragraph', 'width', 'hyphenation'];

export function initializeReaderSettings(reader: HTMLElement, changed: () => void): ReaderSettings {
    let stored: unknown, profile: unknown;
    try { stored = JSON.parse(localStorage.getItem(Key) ?? 'null'); } catch { /* Device preferences are optional. */ }
    try { profile = JSON.parse(reader.dataset.profileSettings ?? 'null'); } catch { /* A profile without choices leaves the device's. */ }
    const settings = readerSettings({ ...frame().first(), ...(stored as object | null), ...(profile as object | null) }, reader.dataset.direction === 'rtl');
    // One request at a time prevents a slower, older response from overwriting newer profile settings.
    const saveError = reader.querySelector<HTMLElement>('[data-role=reader-settings-save-error]');
    let saving = 0, sending = false;
    let queued: string | undefined;
    const flushProfile = async (): Promise<void> => {
        const url = reader.dataset.settingsUrl;
        if (!url || sending || !queued) return;
        sending = true;
        const body = queued;
        queued = undefined;
        try {
            const response = await fetch(url, {
                method: 'PUT', credentials: 'same-origin', keepalive: true,
                headers: { 'Content-Type': 'application/json', RequestVerificationToken: reader.dataset.antiforgery! },
                body
            });
            if (!response.ok) throw new Error('Reader profile settings were rejected.');
            if (!queued && saveError) saveError.hidden = true;
        } catch {
            // Local settings remain usable; the next change retries with the latest complete state.
            if (!queued && saveError) saveError.hidden = false;
        } finally {
            sending = false;
            if (queued) void flushProfile();
        }
    };
    const saveProfile = (now = false): void => {
        if (!reader.dataset.settingsUrl) return;
        queued = JSON.stringify({ fontTypeId: settings.font === 'sans' ? 2 : 1, size: settings.size, lineSpacing: settings.spacing, paragraphSpacing: settings.paragraph,
            textWidth: settings.width, hyphenation: settings.hyphenation });
        if (saveError) saveError.hidden = true;
        window.clearTimeout(saving);
        saving = now ? 0 : window.setTimeout(() => { saving = 0; void flushProfile(); }, 600);
        if (now) void flushProfile();
    };
    const signal = readerLifetime();
    window.addEventListener('pagehide', () => { if (saving || queued) saveProfile(true); }, { signal });
    signal.addEventListener('abort', () => { if (saving || queued) saveProfile(true); });
    const fields = Array.from(reader.querySelectorAll<HTMLInputElement | HTMLSelectElement>('[data-panel=settings] input:not([type=hidden]), [data-panel=settings] select'));
    const names: Record<string, keyof ReaderSettings> = { Size: 'size', Spacing: 'spacing', Paragraph: 'paragraph', FontFamily: 'font', TextWidth: 'width', MarginTop: 'marginTop', MarginBottom: 'marginBottom', MarginInner: 'marginInner', MarginOuter: 'marginOuter', Indent: 'indent', Hyphenation: 'hyphenation', Illustrations: 'illustrations',
        Layout: 'layout', Direction: 'direction', Surface: 'surface', Binding: 'binding', Colour: 'colour', Cover: 'cover', Preset: 'preset', Fit: 'fit', Mode: 'mode' };
    // One button cycles flat pages → book → scrolling; its icon and name show the mode the reader is in.
    const modeButtons = Array.from(reader.querySelectorAll<HTMLElement>('[data-reader-mode]'));
    const mode = () => settings.mode === 'scroll' ? 'scroll' : settings.paging;
    const ways: Record<string, Pick<ReaderSettings, 'mode' | 'paging'>> = { flat: { mode: 'paged', paging: 'flat' }, book: { mode: 'paged', paging: 'book' }, scroll: { mode: 'scroll', paging: 'book' } };
    const apply = (): void => {
        reader.dataset.mode = settings.mode;
        reader.dataset.layout = settings.layout;
        reader.dataset.direction = settings.direction;
        reader.dataset.surface = settings.surface;
        reader.dataset.paperBinding = settings.binding;
        // a soft book keeps its plain cover; the colours show where one is bound
        if (settings.binding === 'hard') reader.dataset.paperCover = settings.cover; else delete reader.dataset.paperCover;
        const covers = reader.querySelector<HTMLElement>('[data-panel=settings] [data-role=cover]');
        if (covers) covers.hidden = settings.binding !== 'hard';
        reader.dataset.paging = settings.paging;
        modeButtons.forEach(button => {
            const name = `${button.dataset.modeLabel}: ${button.getAttribute(`data-label-${mode()}`)}`;
            button.setAttribute('aria-label', name); button.title = name;
        });
        reader.dataset.indent = String(settings.indent);
        reader.dataset.hyphenation = String(settings.hyphenation);
        reader.dataset.illustrations = String(settings.illustrations);
        reader.style.setProperty('--reader-font', settings.font === 'sans' ? "'Segoe UI', system-ui, sans-serif" : "Georgia, 'Iowan Old Style', serif");
        reader.style.setProperty('--reader-text-width', `${settings.width}ch`);
        reader.style.setProperty('--reader-size', `${settings.size}px`);
        reader.style.setProperty('--reader-spacing', String(settings.spacing / 100));
        reader.style.setProperty('--reader-paragraph', String(settings.paragraph / 100));
        reader.style.setProperty('--reader-paper', settings.colour);
        reader.style.setProperty('--reader-ink', contrast(settings.colour, '#000000') > contrast(settings.colour, '#ffffff') ? '#181818' : '#fafafa');
        fields.forEach(field => {
            const key = names[field.name];
            if (!key) return;
            const value = key === 'mode' ? mode() : settings[key];
            if (field instanceof HTMLInputElement && field.type === 'checkbox') field.checked = Boolean(value);
            else if (field instanceof HTMLInputElement && field.type === 'radio') field.checked = field.value === String(value);
            else field.value = String(value);
            if (field instanceof HTMLInputElement && field.type === 'range') frame().slid(field);
            // a dot of a colour shows the colour it stands for, the last one the own colour once one was picked
            const dot = field.nextElementSibling as HTMLElement | null;
            if (field instanceof HTMLInputElement && field.type === 'radio') dot?.style.setProperty('--cat', field.value);
            if (field instanceof HTMLInputElement && field.type === 'color' && dot?.matches('.swatch-dot')) {
                const own = !fields.some(other => other.name === field.name && other.type === 'radio' && other.value === field.value);
                field.parentElement!.classList.toggle('on', own);
                dot.classList.toggle('free', !own);
                dot.classList.toggle('swatch-cat', own);
                dot.style.setProperty('--cat', field.value);
            }
        });
    };
    apply();
    reader.addEventListener('input', event => {
        const field = event.target;
        if (!(field instanceof HTMLInputElement || field instanceof HTMLSelectElement) || !field.closest('[data-panel=settings]') || !field.validity.valid) return;
        const key = names[field.name];
        if (!key) return;
        const value = field instanceof HTMLInputElement && field.type === 'checkbox' ? field.checked
            : key === 'size' || key === 'spacing' || key === 'paragraph' || key === 'width' || key.startsWith('margin') ? Number(field.value) : field.value;
        const next = key === 'mode' ? { ...settings, ...ways[String(value)] } : { ...settings, [key]: value };
        if (key === 'preset') {
            next.spacing = next.preset === 'novel' ? 175 : 165;
            next.surface = next.preset === 'manga' ? 'clean' : 'paper';
            next.layout = 'auto';
        }
        Object.assign(settings, readerSettings(next));
        apply();
        try { localStorage.setItem(Key, JSON.stringify(settings)); } catch { /* Controls still work without storage. */ }
        if (ProfileKeys.includes(key) || key === 'preset') saveProfile();
        changed();
    });
    modeButtons.forEach(button => button.addEventListener('click', () => {
        Object.assign(settings, readerSettings({ ...settings, ...ways[{ flat: 'book', book: 'scroll', scroll: 'flat' }[mode()]] }));
        apply();
        try { localStorage.setItem(Key, JSON.stringify(settings)); } catch { /* Controls still work without storage. */ }
        changed();
    }));
    reader.querySelector('[data-reader-select]')?.addEventListener('click', event => {
        const selected = reader.dataset.selecting !== 'true';
        reader.dataset.selecting = String(selected);
        (event.currentTarget as HTMLElement).setAttribute('aria-pressed', String(selected));
        if (!selected) getSelection()?.removeAllRanges();
        changed();
    });
    frame().chrome(reader);
    return settings;
}
