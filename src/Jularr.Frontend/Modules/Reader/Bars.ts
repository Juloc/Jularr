// When the bars of the reader show. With a mouse only at the top or bottom edge of the window, or by a click in the middle third; never by moving elsewhere and never by turning.

/** How near the top or the bottom the pointer asks for the bars, in pixels. */
export const Zone = 72;
/** How long the bars stay after the pointer left them, in milliseconds. */
export const Rest = 2000;

export const asksForBars = (y: number, height: number): boolean => y >= 0 && y <= height && (y < Zone || y > height - Zone);

/** A click at a place of the page, as a share of its width: turn back (-1), turn on (1) or neither (0, the middle third). */
export const clickSide = (share: number): number => share < 1 / 3 ? -1 : share > 2 / 3 ? 1 : 0;

export type BarEvent =
    | { kind: 'pointer'; asks: boolean }
    | { kind: 'middle' }
    | { kind: 'turn'; fromBars: boolean }
    | { kind: 'keyboard' }
    | { kind: 'panel-closed' }
    | { kind: 'rested'; panelOpen: boolean; keyboardInBars: boolean };

export interface BarState { shown: boolean; near: boolean }
/** What happens with the bars, and with the clock that puts them away: start it, stop it, or leave it. */
export interface BarStep { state: BarState; clock: 'start' | 'stop' | 'keep' }

/** Pinned ("Leiste festhalten") the bars are there whatever happens. */
export function barStep({ shown, near }: BarState, event: BarEvent, pinned = false): BarStep {
    if (pinned) return { state: { shown: true, near: event.kind === 'pointer' ? event.asks : near }, clock: 'stop' };
    switch (event.kind) {
        case 'pointer':
            if (event.asks) return { state: { shown: true, near: true }, clock: 'stop' };
            return { state: { shown, near: false }, clock: near && shown ? 'start' : 'keep' };
        case 'middle':
            return { state: { shown: !shown, near }, clock: 'stop' };
        case 'turn':
            return event.fromBars ? { state: { shown, near }, clock: 'keep' } : { state: { shown: false, near: false }, clock: 'stop' };
        case 'keyboard':
            return { state: { shown: true, near }, clock: 'stop' };
        case 'panel-closed':
            return { state: { shown, near }, clock: shown && !near ? 'start' : 'keep' };
        case 'rested':
            return { state: { shown: event.panelOpen || event.keyboardInBars ? shown : false, near }, clock: 'keep' };
    }
}
