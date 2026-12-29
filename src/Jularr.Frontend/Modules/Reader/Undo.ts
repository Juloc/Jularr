// A bookmark or a note is taken out at once and can be called back for a moment: it is only deleted on the server when that moment is over, or when the reader leaves.
import { readerLifetime } from './Lifetime';

const Moment = 6000;
let waiting: { done: () => void; back: () => void; timer: number } | undefined;

/** Deletes now what is still waiting for its moment to pass. */
export function flushUndo(): void {
    waiting?.done();
}

/** Hides the line and deletes it later. False where the page has no message to call it back with. */
export function removeWithUndo(reader: HTMLElement, item: HTMLElement, remove: () => Promise<boolean>, changed: () => void): boolean {
    const message = reader.querySelector<HTMLElement>('[data-role=undo]');
    if (!message) return false;
    flushUndo();
    item.hidden = true;
    item.dataset.removed = 'true';
    changed();
    message.hidden = false;
    // A message outside an open panel lies under it: as a popover of its own it is on top.
    message.popover = 'manual';
    message.showPopover?.();
    const close = () => {
        window.clearTimeout(waiting?.timer);
        waiting = undefined;
        message.hidden = true;
        if (message.matches(':popover-open')) message.hidePopover();
    };
    const back = () => {
        close();
        item.hidden = false;
        delete item.dataset.removed;
        changed();
    };
    const done = () => {
        close();
        void remove().then(gone => { if (gone) item.remove(); else back(); changed(); });
    };
    waiting = { done, back, timer: window.setTimeout(done, Moment) };
    return true;
}

export function initializeUndo(reader: HTMLElement): void {
    reader.querySelector('[data-role=undo]')?.addEventListener('click', event => {
        if (!(event.target as Element).closest('a')) return;
        event.preventDefault();
        event.stopPropagation();
        waiting?.back();
    });
    window.addEventListener('pagehide', flushUndo, { signal: readerLifetime() });
}
