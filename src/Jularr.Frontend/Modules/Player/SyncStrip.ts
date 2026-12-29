// The strip over the picture with which sound or subtitles are set against it: a ruler to drag, keys, a figure to type, the tempo and "fits here". The film keeps playing.
import { moved, offsetText, stepTempo, twoPoint, typedOffset, type Point, type Timing } from "./SyncMath";

export interface SyncTarget {
    /** What is moved, as the strip's heading. */
    name: string;
    limit: number;
    get(): Timing;
    /** Sets the timing. While the ruler is dragged it is not yet settled: what costs a new stream waits. */
    set(timing: Timing, settled: boolean): void;
    reset(): void;
    /** The lines of a subtitle in its own time, in milliseconds; sound has none. */
    lines?(): { start: number; end: number; text: string }[];
    /** Moves the nearest line to now; false when none is near. */
    lineNow?(): boolean;
    /** What the strip says under itself: that it is remembered, or that the stream is being started anew. */
    state(): string;
}

export interface SyncStrip {
    open(target: SyncTarget): void;
    close(): void;
    readonly isOpen: boolean;
}

// Seconds the ruler shows to each side of the middle.
const Reach = 10;

export function syncStrip(player: HTMLElement, video: HTMLVideoElement, changed: () => void, signal: AbortSignal): SyncStrip | null {
    const strip = player.querySelector<HTMLElement>("[data-role=sync]");
    if (!strip) return null;
    const part = <T extends HTMLElement>(role: string) => strip.querySelector<T>(`[data-role=sync-${role}]`)!;
    const ruler = part("ruler"), blocks = part("blocks"), middle = part("now"), figure = part<HTMLInputElement>("figure"), title = part("title"), note = part("note");
    const tempoPanel = player.querySelector<HTMLElement>("#player-tempo");
    const locale = document.documentElement.lang || undefined;
    let target: SyncTarget | null = null;
    let first: Point | null = null;
    let message = "";
    let messageTimer = 0;
    let frame = 0;
    let drawn = "";
    let grabbed: { x: number; timing: Timing } | null = null;

    const say = (name: string) => {
        message = strip.querySelector(`[data-sync-word="${name}"]`)?.textContent ?? "";
        clearTimeout(messageTimer);
        messageTimer = window.setTimeout(() => { message = ""; }, 6_000);
    };
    const tempoText = (tempo: number) => tempo === 1 ? strip.querySelector('[data-sync-word="off"]')?.textContent ?? "" : `${(tempo * 100).toLocaleString(locale, { maximumFractionDigits: 1 })} %`;

    function show(): void {
        if (!target) return;
        const timing = target.get();
        if (document.activeElement !== figure) figure.value = offsetText(timing.offsetMs, locale);
        note.textContent = message || target.state();
        ruler.setAttribute("aria-valuenow", String(timing.offsetMs));
        ruler.setAttribute("aria-valuetext", offsetText(timing.offsetMs, locale));
        player.querySelectorAll("[data-shows=sync-tempo]").forEach(word => { word.textContent = tempoText(timing.tempo); });
        tempoPanel?.querySelectorAll<HTMLInputElement>("input[type=radio]").forEach(input => { input.checked = Number(input.value) === timing.tempo; });
    }

    // Subtitles: their lines as blocks around "now". Sound: the seconds it is moved by, the block "0" being the file's own place.
    function draw(): void {
        if (!target) return;
        show();
        const timing = target.get();
        const now = video.currentTime * 1000;
        const width = ruler.clientWidth;
        const at = (ms: number) => width / 2 + ms * width / (Reach * 2_000);
        const shown = target.lines
            ? target.lines().map(line => ({ from: at(line.start / timing.tempo + timing.offsetMs - now), to: at(line.end / timing.tempo + timing.offsetMs - now), text: line.text }))
                .filter(line => line.to > 0 && line.from < width)
            : Array.from({ length: Reach * 2 + 1 }, (_, place) => place - Reach).map(second => ({ from: at(timing.offsetMs + second * 1000) - 1, to: at(timing.offsetMs + second * 1000) + 1, text: second === 0 ? "0" : "" }));     // only the file's own place is named: the figure says how far it is moved
        // sound has no lines to read: the figure stands in the middle of its ruler
        middle.hidden = !!target.lines;
        middle.textContent = offsetText(timing.offsetMs, locale);
        const signature = shown.map(block => `${Math.round(block.from)}${block.text}`).join();
        if (signature !== drawn) {
            drawn = signature;
            blocks.replaceChildren(...shown.map(block => {
                const element = document.createElement("span");
                element.className = target!.lines ? "player__block" : "player__tick";
                element.style.left = `${block.from}px`;
                element.style.width = `${Math.max(2, block.to - block.from - 2)}px`;
                element.textContent = block.text;
                return element;
            }));
        }
    }

    const run = () => { draw(); frame = requestAnimationFrame(run); };
    const set = (timing: Timing, settled = true) => { target?.set(timing, settled); draw(); };
    const nudge = (byMs: number) => { if (target) set(moved(target.get(), byMs, target.limit)); };

    function fits(): void {
        if (!target) return;
        const point = { videoMs: video.currentTime * 1000, timing: target.get() };
        if (!first) { first = point; say("first"); return; }
        const result = twoPoint(first, point, target.limit);
        if (result === "tooClose") { say(result); return; }
        first = null;
        if (result === "doesNotFit") { say(result); return; }
        set(result);
        say("fitted");
    }

    function close(): void {
        if (!target) return;
        target = null;
        cancelAnimationFrame(frame);
        strip!.hidden = true;
        player.classList.remove("player--sync");
        changed();
    }

    ruler.addEventListener("pointerdown", event => {
        if (!target) return;
        grabbed = { x: event.clientX, timing: target.get() };
        ruler.setPointerCapture(event.pointerId);
        event.preventDefault();
    });
    ruler.addEventListener("pointermove", event => {
        if (grabbed && target) set(moved(grabbed.timing, Math.round((event.clientX - grabbed.x) / ruler.clientWidth * Reach * 200) * 10, target.limit), false);
    });
    for (const name of ["pointerup", "pointercancel"]) ruler.addEventListener(name, () => { if (grabbed && target) set(target.get()); grabbed = null; });
    figure.addEventListener("change", () => {
        const typed = typedOffset(figure.value);
        figure.blur();
        if (typed !== null && target) set(moved({ ...target.get(), offsetMs: typed }, 0, target.limit));
    });
    figure.addEventListener("keydown", event => { if (event.key === "Enter") figure.blur(); });
    player.addEventListener("click", event => {
        const key = (event.target as Element).closest<HTMLElement>("[data-sync]");
        if (!key || !target) return;
        switch (key.dataset.sync) {
            case "by": nudge(Number(key.dataset.by)); break;
            case "line": if (!target.lineNow?.()) say("noLine"); draw(); break;
            case "fits": fits(); break;
            case "reset": first = null; target.reset(); draw(); break;
            case "tempo-by": set({ ...target.get(), tempo: stepTempo(target.get().tempo, Number(key.dataset.by)) }); break;
            case "close": close(); break;
        }
    }, { signal });
    tempoPanel?.addEventListener("change", event => {
        const value = (event.target as HTMLInputElement).value;
        if (target) set({ ...target.get(), tempo: Number(value) });
    });
    // Arrow keys move by 10 ms, with Shift by 100 ms; Escape ends. They come before the player's own keys.
    document.addEventListener("keydown", event => {
        if (!target || (event.target as Element).closest("input") || player.querySelector(":popover-open")) return;
        if (event.key === "Escape") close();
        else if (event.key === "ArrowLeft" || event.key === "ArrowRight") nudge((event.key === "ArrowLeft" ? -1 : 1) * (event.shiftKey ? 100 : 10));
        else return;
        event.preventDefault();
        event.stopImmediatePropagation();
    }, { signal, capture: true });
    signal.addEventListener("abort", () => cancelAnimationFrame(frame));

    return {
        get isOpen() { return target !== null; },
        open(next) {
            player.querySelectorAll<HTMLElement>(":popover-open").forEach(panel => panel.hidePopover());
            target = next;
            first = null;
            message = "";
            drawn = "";
            title.textContent = next.name;
            const line = strip.querySelector<HTMLElement>("[data-sync=line]")!;
            line.hidden = !next.lineNow;
            strip.hidden = false;
            player.classList.add("player--sync");
            cancelAnimationFrame(frame);
            run();
            changed();
        },
        close
    };
}
