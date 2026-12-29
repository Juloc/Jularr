// Another chapter of the same book: opened in place by the reader when it can, else as a page.
let open: ((address: string) => void) | undefined;

export function handleChapters(handler: (address: string) => void): void {
    open = handler;
}

export function openChapter(address: string): void {
    if (open) open(address);
    else location.assign(address);
}

// The chapter before or after the one that is shown or already asked for, at its first page.
let step: ((delta: number) => void) | undefined;

export function handleSteps(handler: (delta: number) => void): void {
    step = handler;
}

export function stepChapter(delta: number): void {
    step?.(delta);
}
