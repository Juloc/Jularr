// The right click in the reader (a long press where the browser says so): the kit's menu at the pointer, with what belongs to what lies there: marked words, a mark, or the page.
// Shift with the right click keeps the browser's own menu. The menu is written by the server (ReaderView); reader.js opens it with the kit's menu-at.js.
import type { Markings } from './highlights';

export interface MenuBook {
    content: HTMLElement;
    marks: Markings;
    /** The first block of the page that shows, for a right click beside the text. */
    first: () => HTMLElement | undefined;
}

interface Place { node: Node; offset: number }

// The text position in a block of the chapter.
function inBlock(content: HTMLElement, block: string, offset: number): Place | undefined {
    const element = content.querySelector<HTMLElement>(`[data-b="${block}"]`);
    if (!element) return undefined;
    const walker = document.createTreeWalker(element, NodeFilter.SHOW_TEXT);
    let count = 0, last: Text | undefined;
    for (let text = walker.nextNode() as Text | null; text; text = walker.nextNode() as Text | null) {
        if (count + text.length > offset) return { node: text, offset: offset - count };
        count += text.length;
        last = text;
    }
    return last ? { node: last, offset: last.length } : undefined;
}

function caret(x: number, y: number): Place | undefined {
    const doc = document as Document & { caretPositionFromPoint?(x: number, y: number): { offsetNode: Node; offset: number } | null };
    const at = doc.caretPositionFromPoint?.(x, y);
    if (at) return { node: at.offsetNode, offset: at.offset };
    const range = doc.caretRangeFromPoint?.(x, y);
    return range ? { node: range.startContainer, offset: range.startOffset } : undefined;
}

// Where in the chapter a place of the window is: in the text itself, or in the printed line of the book view that stands for it. A printed line lets the pointer
// through, but the text position is still found in it. Nothing where the place lies on no words.
function placeAt(book: MenuBook, x: number, y: number): Place | undefined {
    const at = caret(x, y), element = at?.node.parentElement;
    if (!at || !element) return undefined;
    const box = element.getBoundingClientRect();
    if (x < box.left || x > box.right || y < box.top || y > box.bottom) return undefined;
    const ink = element.closest<HTMLElement>('[data-print-block]');
    if (ink) return inBlock(book.content, ink.dataset.printBlock!, Number(ink.dataset.printStart) + at.offset);
    return book.content.contains(at.node) ? at : undefined;
}

export function initializeReaderMenu(reader: HTMLElement, book?: MenuBook): void {
    const menu = reader.querySelector<HTMLDetailsElement>('[data-role=menu] details');
    if (!menu) return;
    menu.querySelector('summary')!.hidden = true;
    const items = Array.from(menu.querySelectorAll<HTMLButtonElement>('button[name=reader-menu]'));
    let words = '';
    let place: Place | undefined;
    const press = (selector: string) => reader.querySelector<HTMLElement>(selector)?.click();

    reader.addEventListener('contextmenu', event => {
        const target = event.target as Element;
        if (event.shiftKey || !target.closest('.reader__canvas') || target.closest('a, input, textarea, .reader__turns, [data-role=menu]')) return;
        event.preventDefault();
        const selection = getSelection();
        const range = book && selection && !selection.isCollapsed && book.content.contains(selection.getRangeAt(0).commonAncestorContainer) ? selection.getRangeAt(0).cloneRange() : undefined;
        words = range ? selection!.toString().replace(/\s+/g, ' ').trim() : '';
        place = range ? { node: range.startContainer, offset: range.startOffset } : book && (placeAt(book, event.clientX, event.clientY) ?? (first => first && { node: first, offset: 0 })(book.first()));
        const taken = range ? book!.marks.words(range) : false;
        const mark = !taken && book ? book.marks.at(place?.node) : false;
        const shown = taken ? ['colour1', 'colour2', 'colour3', 'colour4', 'note', 'read', 'search', 'copy']
            : mark ? ['colour1', 'colour2', 'colour3', 'colour4', 'note', 'remove']
                : [...book ? ['read'] : [], 'bookmark', 'contents', 'look', ...document.fullscreenEnabled ? ['fullscreen'] : []];
        items.forEach(item => {
            item.hidden = !shown.includes(item.value);
            if (item.value.startsWith('colour')) item.dataset.color = item.value.slice(6);
        });
        menu.dispatchEvent(new CustomEvent('reader-menu', { bubbles: true, detail: { x: event.clientX, y: event.clientY } }));
    });

    menu.addEventListener('click', event => {
        const item = (event.target as Element).closest<HTMLButtonElement>('button[name=reader-menu]');
        if (!item) return;
        menu.open = false;
        const what = item.value;
        if (what.startsWith('colour')) book?.marks.colour(Number(what.slice(6)));
        else if (what === 'note') book?.marks.note();
        else if (what === 'remove') book?.marks.remove();
        else if (what === 'copy') void (navigator.clipboard?.writeText(words) ?? Promise.resolve(document.execCommand('copy')));
        else if (what === 'read' && place) reader.dispatchEvent(new CustomEvent('reader-read-from', { detail: place }));
        else if (what === 'bookmark') press('[data-reader-bookmark]');
        else if (what === 'contents') press('.reader__tools [popovertarget=reader-contents]');
        else if (what === 'look') press('.reader__tools [popovertarget=reader-look]');
        else if (what === 'fullscreen') press('[data-reader-fullscreen]');
        else if (what === 'search') {
            const panel = reader.querySelector<HTMLElement>('#reader-contents')!;
            const field = panel.querySelector<HTMLInputElement>('input[name=q]')!;
            field.value = words.slice(0, 100);
            field.form!.requestSubmit();
        }
    });
}
