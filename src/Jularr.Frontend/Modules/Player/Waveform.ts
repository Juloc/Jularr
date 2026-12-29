// The sound of the file as a wave behind the ruler of the sync strip: peaks the server takes out of the file, a window around "now" and a piece ahead. It moves with the
// picture, and the sound's own shift and tempo move it. Where it cannot be read the ruler stays as it is, without a word.
import type { Backdrop } from "./SyncStrip";
import { Reach } from "./SyncStrip";
import { trackTime, type Timing } from "./SyncMath";

// What one request holds, how much of it lies before "now", and how long one peak lasts (the server's).
const Window = 90_000, Behind = 25_000, Peak = 50;

export function waveform(ruler: HTMLElement, address: () => string | null, sound: () => Timing): Backdrop {
    // made here: it says nothing to a page without the program
    const canvas = document.createElement("canvas");
    canvas.setAttribute("aria-hidden", "true");
    canvas.hidden = true;
    ruler.prepend(canvas);
    let held: { url: string; from: number; peaks: Uint8Array } | null = null;
    let loading: AbortController | null = null;
    let failed = "";
    let drawn = "";

    async function load(url: string, from: number): Promise<void> {
        const request = loading = new AbortController();
        try {
            const response = await fetch(`${url}?from=${from}&length=${Window}`, { credentials: "same-origin", signal: request.signal });
            if (!response.ok) throw new Error("waveform");
            held = { url, from, peaks: new Uint8Array(await response.arrayBuffer()) };
        } catch {
            if (!request.signal.aborted) failed = url;
        } finally {
            if (loading === request) loading = null;
        }
    }

    return {
        draw(videoMs) {
            const url = address();
            if (!url || url === failed) { canvas.hidden = true; return; }
            const width = canvas.clientWidth, height = canvas.clientHeight;
            const timing = sound();
            // the track's own time at the left end and at the right end of the ruler
            const left = trackTime(videoMs - Reach * 1000, timing), right = trackTime(videoMs + Reach * 1000, timing);
            const covered = held !== null && held.url === url && held.from <= Math.max(0, left) && held.from + Window >= right + 5_000;
            if (!covered && !loading) void load(url, Math.max(0, Math.floor((trackTime(videoMs, timing) - Behind) / 1000) * 1000));
            if (canvas.hidden) canvas.hidden = false;
            if (!held || held.url !== url || width === 0) return;
            const signature = `${held.from} ${width} ${height} ${Math.round(videoMs * width / (Reach * 2_000))} ${timing.offsetMs} ${timing.tempo}`;
            if (signature === drawn) return;
            drawn = signature;
            canvas.width = width;
            canvas.height = height;
            const brush = canvas.getContext("2d")!;
            // quiet, behind the lines
            brush.fillStyle = getComputedStyle(canvas).color;
            brush.globalAlpha = 0.4;
            const each = (right - left) / width;
            for (let x = 0; x < width; x++) {
                const at = Math.floor((left + x * each - held.from) / Peak);
                const loud = at < 0 || at >= held.peaks.length ? 0 : held.peaks[at] / 255;
                if (loud > 0) brush.fillRect(x, (height - Math.max(1, loud * height)) / 2, 1, Math.max(1, loud * height));
            }
        },
        close() {
            loading?.abort();
            loading = null;
            held = null;
            failed = drawn = "";
        }
    };
}
