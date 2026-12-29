import type { ReaderSettings } from './Settings';

// What the page around a book does for it. The old pages and the new ones have different bars and panels; the book in them is the same.
export interface Frame {
    /** The keys, bars and panels around the page of this book. */
    chrome(reader: HTMLElement): void;
    /** What a device without a choice of its own starts with. */
    first(): Partial<ReaderSettings>;
    /** The value of a slider was set by the program: its filled share follows. */
    slid(input: HTMLInputElement): void;
    /** A panel lies over the page, so the arrow keys are not the book's. */
    covered(reader: HTMLElement): boolean;
    /** The answer of the server was made by another version of the app than this page. */
    newVersion(html: string): boolean;
    /** The person's notes in this book changed: one was made, reworded or taken out. */
    noted(reader: HTMLElement): void;
    /** Another chapter has taken the place of the one before. */
    swapped(next: HTMLElement, previous: HTMLElement): void;
}

let used: Frame | undefined;

export function useFrame(frame: Frame): void { used = frame; }

export function frame(): Frame {
    if (!used) throw new Error("The reader was not started.");
    return used;
}
