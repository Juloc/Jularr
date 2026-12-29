// In this browser one medium at a time plays: the video player, read aloud, the music of the bar and a second tab share it. Plain script, because
// both sides read this one file: the bundles (through MediaFocus.ts) and the bar's player of the new pages (Jularr.Web embeds it). Nothing here reaches another device.

// A medium that starts takes the focus; the one that had it pauses. The same goes for another tab of the same browser.
export function createFocus(channel, tab = Math.random().toString(36).slice(2)) {
    let current = null;
    if (channel) {
        channel.onmessage = event => {
            if (event.data === tab || !current) return;
            const loser = current;
            current = null;
            loser.pause();
        };
    }

    return {
        claim(id, pause) {
            if (current && current.id !== id) current.pause();
            current = { id, pause };
            channel?.postMessage(tab);
        },
        release(id) { if (current?.id === id) current = null; },
        owner: () => current?.id ?? null
    };
}

// The one instance of this page, whichever script comes first.
export const focus = globalThis.__jularrFocus ??= createFocus(typeof document === 'object' && typeof BroadcastChannel === 'function' ? new BroadcastChannel('jularr-media') : null);
