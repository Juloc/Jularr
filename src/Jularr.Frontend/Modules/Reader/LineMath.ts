// The arithmetic of the line under the book: which page a place on it lands on. Positions are shares from 0 to 1 of the book's characters; page counts are the ones counted for this screen.
import { fractionInSection, sectionAt } from './ProgressMath';

export interface Landing {
    section: number;
    /** How far into the section, from 0 to 1. */
    inside: number;
    /** The page one lands on: of the whole book once it is counted, else of the chapter that is open, else unknown. */
    page: number | undefined;
}

export interface LineBook {
    offsets: number[];
    total: number;
    /** The pages of every section; none while they are still being counted. */
    counts: number[] | undefined;
    /** The open section and its pages. */
    section: number;
    pages: number;
}

const pageIn = (inside: number, pages: number): number => Math.min(pages, Math.floor(inside * pages + 1e-6) + 1);

export const pagesBefore = (counts: number[], section: number): number => counts.slice(0, section).reduce((sum, count) => sum + count, 0);

export function landing(book: LineBook, fraction: number): Landing {
    const section = book.offsets.length ? sectionAt(book.offsets, book.total, fraction) : book.section;
    // the last stretch of a chapter is its end
    const near = fractionInSection(book.offsets, book.total, section, fraction);
    const inside = near >= .995 ? 1 : near;
    const counted = book.counts?.[section];
    const page = book.counts && counted ? pagesBefore(book.counts, section) + pageIn(inside, counted)
        : section === book.section && book.pages > 0 ? pageIn(inside, book.pages) : undefined;
    return { section, inside, page };
}

/** Where a small card above the line stands: its middle over the place, its edges never outside the line. */
export function cardPlace(fraction: number, line: number, card: number, rtl: boolean): number {
    const at = (rtl ? 1 - fraction : fraction) * line;
    return Math.max(0, Math.min(Math.max(0, line - card), at - card / 2));
}

/**
 * The groove of the line with its chapters: a fine gap where each one begins, and the stretch of the one that is read tinted up to its end. It is the kit's groove (--groove of .rng) with these layers on it.
 * starts: where the chapters begin, as shares of the line; at: where one is. Empty without chapters, so the kit's own groove stays.
 */
export function chapterGroove(starts: readonly number[], at: number, rtl: boolean, width = 0): string {
    const sorted = [...new Set(starts.filter(start => start >= 0 && start < 1))].sort((a, b) => a - b);
    if (!sorted.some(start => start > 0)) return '';
    const way = rtl ? 'to left' : 'to right';
    // the ends of the groove lie half a knob (9px) beyond the knob's way
    const place = (share: number, shift = 0): string => share <= 0 ? '0px' : share >= 1 ? '100%' : `calc(${(share * 100).toFixed(3)}% + ${(9 - 18 * share + shift).toFixed(2)}px)`;
    const half = sorted.length > 40 ? .5 : 1;
    // on a narrow line many chapters would make a dashed one: a gap only where the one before is far enough
    let drawn = 0;
    const marked = sorted.filter(start => {
        if (start <= 0 || width > 0 && (start - drawn) * width < 8) return false;
        drawn = start;
        return true;
    });
    const gaps = marked.map(start => `transparent ${place(start, -half)}, var(--surface) ${place(start, -half)} ${place(start, half)}, transparent ${place(start, half)}`);
    const from = sorted.filter(start => start <= at + 1e-4).at(-1) ?? 0, to = sorted.find(start => start > at + 1e-4) ?? 1;
    return [`linear-gradient(${way}, ${gaps.join(', ')})`,
        `linear-gradient(${way}, var(--accent) var(--p), transparent var(--p))`,
        `linear-gradient(${way}, transparent ${place(from)}, color-mix(in srgb, var(--accent) 45%, transparent) ${place(from)} ${place(to)}, transparent ${place(to)})`,
        'var(--slider-rail)'].join(', ');
}
