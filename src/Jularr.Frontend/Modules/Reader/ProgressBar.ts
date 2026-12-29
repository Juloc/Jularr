import { frame } from './Frame';
import { bookFraction, chapterAt, fractionInSection, Resolution, sectionAt, type Chapter } from './ProgressMath';
import { openChapter } from './ChapterNavigation';
import { initializeLineCard } from './LineCard';
import { chapterGroove, landing } from './LineMath';

interface Paging { seek(fraction: number): void; share(): number }

// The bottom bar's progress slider for prose: the whole book from 0 to 1000, ticks where chapters begin, its percent and chapter beside it.
// Dragging previews the chapter and percent; releasing goes there, inside this chapter by page, to another by opening it.
export function initializeProgressBar(reader: HTMLElement, paging: Paging) {
    const seek = reader.querySelector<HTMLElement>('[data-role=seek]');
    const input = seek?.querySelector<HTMLInputElement>('input[type=range]');
    const ticks = seek?.querySelector<HTMLElement>('[data-role=ticks]');
    const percent = reader.querySelector<HTMLElement>('[data-role=position]');
    const caption = reader.querySelector<HTMLElement>('[data-role=caption] .truncated__text');
    if (!seek || !input) return { refresh: () => {} };
    const offsets = (reader.dataset.offsets ?? '').split(',').filter(Boolean).map(Number).filter(Number.isFinite);
    const total = Math.max(1, Number(reader.dataset.total));
    const before = Number(reader.dataset.before), characters = Number(reader.dataset.characters), section = Number(reader.dataset.section);
    let chapters: Chapter[] = [];
    try {
        const parsed: unknown = JSON.parse(reader.dataset.chapters ?? '[]');
        if (Array.isArray(parsed)) chapters = parsed.filter(item => item && typeof item.section === 'number' && typeof item.before === 'number').map(item => ({ section: item.section, title: String(item.title ?? ''), before: item.before }));
    } catch { /* Without chapters there are no ticks, the slider still seeks. */ }
    const title = caption?.textContent ?? '';
    let dragging = false;
    initializeLineCard(reader, input, fraction => {
        const counts = reader.dataset.bookPageState === 'ready' ? reader.dataset.bookCounts?.split(',').map(Number) : undefined;
        const at = landing({ offsets, total, counts, section, pages: Number(reader.dataset.pageCount) || 0 }, fraction);
        return { title: chapterAt(chapters, fraction)?.title ?? '', page: at.page === undefined ? '' : `${reader.dataset.landsLabel} ${at.page}` };
    });

    seek.hidden = false;
    input.min = '0'; input.max = String(Resolution); input.step = '1';
    for (const chapter of chapters) {
        const tick = document.createElement('span');
        tick.className = 'reader__tick';
        tick.style.setProperty('--tick', `${Math.min(100, Math.max(0, chapter.before * 100))}%`);
        ticks?.append(tick);
    }

    const show = (fraction: number): void => {
        const value = Math.round(fraction * Resolution);
        input.valueAsNumber = value;
        frame().slid(input);
        // the new page draws the chapters into the line itself
        if (!ticks) input.style.setProperty('--groove', chapterGroove(chapters.map(chapter => chapter.before), fraction, reader.dataset.direction === 'rtl', input.clientWidth));
        const label = `${Math.round(fraction * 100)} %`;
        input.setAttribute('aria-valuetext', label);
        if (percent) percent.textContent = label;
    };
    const refresh = (): void => {
        if (dragging) return;
        show(bookFraction(before, characters, total, paging.share()));
        if (caption) caption.textContent = title;
    };
    input.addEventListener('input', () => {
        dragging = true;
        const fraction = input.valueAsNumber / Resolution;
        show(fraction);
        // While it is dragged the caption names the chapter under the thumb.
        if (caption) caption.textContent = chapterAt(chapters, fraction)?.title || title;
    });
    input.addEventListener('change', () => {
        dragging = false;
        const fraction = input.valueAsNumber / Resolution;
        const target = offsets.length ? sectionAt(offsets, total, fraction) : section;
        // The last stretch of a chapter is its end.
        const near = fractionInSection(offsets, total, target, fraction);
        const inside = near >= .995 ? 1 : near;
        if (target === section) { paging.seek(inside); return; }
        openChapter(`?s=${target}&f=${inside.toFixed(4)}`);
    });
    input.addEventListener('blur', () => { dragging = false; refresh(); });
    return { refresh };
}
