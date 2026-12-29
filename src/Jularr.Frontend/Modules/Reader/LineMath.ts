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
