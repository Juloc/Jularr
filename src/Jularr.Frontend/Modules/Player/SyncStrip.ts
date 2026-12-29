// The strip over the picture with which sound or subtitles are set against it: keys, a figure to type, a ruler to drag with the lines of the subtitles on it, and behind
// "Does it drift apart?" the tempo and the two places. The film keeps playing.
import { moved, offsetText, stepTempo, twoPoint, typedOffset, type Point, type Timing } from "./SyncMath";

export interface SyncLine { start: number; end: number; text: string }

export interface SyncTarget {
    /** What is moved, as the strip's heading. */
    name: string;
    limit: number;
    get(): Timing;
    /** Sets the timing. While the ruler is dragged it is not yet settled: what costs a new stream waits. */
    set(timing: Timing, settled: boolean): void;
    reset(): void;
    /** The lines of a subtitle in its own time, in milliseconds; sound has none. */
    lines?(): SyncLine[];
    /** The line that starts here in the track's own time is the one being spoken now. */
    startLine?(startMs: number): void;
    /** What has to be said now instead of how to use the ruler: that the sound is being loaded again. */
    note?(): string;
}

export interface SyncStrip {
    open(target: SyncTarget): void;
    close(): void;
    readonly isOpen: boolean;
}

// Seconds the ruler shows to each side of the middle.
export const Reach = 10;
// A press that moves less than this is a press, not a drag.
const Press = 5;

/** What is drawn behind the ruler besides the lines, moved along with every frame. */
export interface Backdrop {
    draw(videoMs: number): void;
    close(): void;
}

export function syncStrip(player: HTMLElement, video: HTMLVideoElement, changed: () => void, signal: AbortSignal, backdrop?: Backdrop): SyncStrip | null {
    const strip = player.querySelector<HTMLElement>("[data-role=sync]");
    if (!strip) return null;
    const part = <T extends HTMLElement>(role: string) => strip.querySelector<T>(`[data-role=sync-${role}]`)!;
    const ruler = part("ruler"), blocks = part("blocks"), middle = part("now"), figure = part<HTMLInputElement>("figure"), title = part("title"), note = part("note"), words = part("words");
    const reset = strip.querySelector<HTMLElement>("[data-sync=reset]")!;
    const tempoPanel = player.querySelector<HTMLElement>("#player-tempo");
    const firstStep = tempoPanel?.querySelector<HTMLButtonElement>("[data-sync=first]"), secondStep = tempoPanel?.querySelector<HTMLButtonElement>("[data-sync=second]");
    const fitState = tempoPanel?.querySelector<HTMLElement>("[data-role=sync-fit]");
    const locale = document.documentElement.lang || undefined;
    let target: SyncTarget | null = null;
    let first: Point | null = null;
    let frame = 0;
    let drawn = "";
    let grabbed: { x: number; timing: Timing; line: number | null; dragged: boolean } | null = null;

    const word = (name: string) => strip.querySelector(`[data-sync-word="${name}"]`)?.textContent ?? "";
    const tempoText = (tempo: number) => tempo === 1 ? word("off") : `${(tempo * 100).toLocaleString(locale, { maximumFractionDigits: 1 })} %`;
    const clock = (ms: number) => `${Math.floor(ms / 60_000)}:${String(Math.floor(ms / 1000) % 60).padStart(2, "0")}`;

    // The figure in words: later or earlier than the file has it, and the tempo where it is changed.
    function meaning(timing: Timing): string {
        const shift = timing.offsetMs === 0 ? word("same") : word(timing.offsetMs > 0 ? "later" : "earlier").replace("{0}", offsetText(Math.abs(timing.offsetMs), locale).replace("+", ""));
        return timing.tempo === 1 ? shift : `${shift} · ${word("tempo")} ${tempoText(timing.tempo)}`;
    }

    // Only what differs is written, so that a screen reader and a press are not disturbed with every frame.
    const write = (element: HTMLElement, text: string) => { if (element.textContent !== text) element.textContent = text; };

    function show(): void {
        if (!target) return;
        const timing = target.get();
        const shift = offsetText(timing.offsetMs, locale);
        if (document.activeElement !== figure) figure.value = shift;
        reset.hidden = timing.offsetMs === 0 && timing.tempo === 1;
        write(words, meaning(timing));
        write(note, target.note?.() || word(target.lines ? "hint.subtitles" : "hint.sound"));
        ruler.setAttribute("aria-valuenow", String(timing.offsetMs));
        ruler.setAttribute("aria-valuetext", meaning(timing));
        player.querySelectorAll("[data-shows=sync-tempo]").forEach(element => write(element as HTMLElement, tempoText(timing.tempo)));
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
            ? target.lines().map(line => ({ from: at(line.start / timing.tempo + timing.offsetMs - now), to: at(line.end / timing.tempo + timing.offsetMs - now), text: line.text, start: line.start }))
                .filter(line => line.to > 0 && line.from < width)
            : Array.from({ length: Reach * 2 + 1 }, (_, place) => place - Reach).map(second => ({ from: at(timing.offsetMs + second * 1000) - 1, to: at(timing.offsetMs + second * 1000) + 1, text: second === 0 ? "0" : "", start: 0 }));     // only the file's own place is named: the figure says how far it is moved
        // sound has no lines to read: the figure stands in the middle of its ruler
        middle.hidden = !!target.lines;
        write(middle, offsetText(timing.offsetMs, locale));
        const signature = shown.map(block => `${Math.round(block.from)}${block.text}`).join();
        if (signature !== drawn) {
            drawn = signature;
            blocks.replaceChildren(...shown.map(block => {
                const element = document.createElement("span");
                element.className = target!.lines ? "player__block" : "player__tick";
                element.style.left = `${block.from}px`;
                element.style.width = `${Math.max(2, block.to - block.from - 2)}px`;
                element.textContent = block.text;
                if (target!.lines) element.dataset.start = String(block.start);
                return element;
            }));
        }
        backdrop?.draw(now);
    }

    const run = () => { draw(); frame = requestAnimationFrame(run); };
    const set = (timing: Timing, settled = true) => { target?.set(timing, settled); draw(); };
    const nudge = (byMs: number) => { if (target) set(moved(target.get(), byMs, target.limit)); };

    // The two places: the first is kept, the second works out the shift and the tempo of the whole film.
    function showSteps(message = ""): void {
        if (firstStep) write(firstStep.querySelector<HTMLElement>(".over-value")!, first ? clock(first.videoMs) : "");
        if (secondStep) secondStep.disabled = !first;
        if (fitState) { write(fitState, message); fitState.hidden = !message; }
    }

    function second(): void {
        if (!target || !first) return;
        const result = twoPoint(first, { videoMs: video.currentTime * 1000, timing: target.get() }, target.limit);
        if (result === "tooClose") { showSteps(word(result)); return; }
        first = null;
        if (result === "doesNotFit") { showSteps(word(result)); return; }
        set(result);
        showSteps(word("fitted"));
    }

    function close(): void {
        if (!target) return;
        target = null;
        cancelAnimationFrame(frame);
        tempoPanel?.hidePopover();
        backdrop?.close();
        strip!.hidden = true;
        player.classList.remove("player--sync");
        player.style.removeProperty("--over-bottom");
        changed();
    }

    ruler.addEventListener("pointerdown", event => {
        if (!target) return;
        const line = (event.target as HTMLElement).dataset?.start;
        grabbed = { x: event.clientX, timing: target.get(), line: line === undefined ? null : Number(line), dragged: false };
        ruler.setPointerCapture(event.pointerId);
        event.preventDefault();
    });
    ruler.addEventListener("pointermove", event => {
        if (!grabbed || !target) return;
        const by = event.clientX - grabbed.x;
        grabbed.dragged ||= Math.abs(by) >= Press;
        if (grabbed.dragged) set(moved(grabbed.timing, Math.round(by / ruler.clientWidth * Reach * 200) * 10, target.limit), false);
    });
    for (const name of ["pointerup", "pointercancel"]) ruler.addEventListener(name, event => {
        if (!grabbed || !target) return;
        if (grabbed.dragged) set(target.get());
        else if (event.type === "pointerup" && grabbed.line !== null) { target.startLine?.(grabbed.line); draw(); }
        grabbed = null;
    });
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
            case "first": first = { videoMs: video.currentTime * 1000, timing: target.get() }; showSteps(); break;
            case "second": second(); break;
            case "reset": first = null; target.reset(); showSteps(); draw(); break;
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
    signal.addEventListener("abort", () => { cancelAnimationFrame(frame); backdrop?.close(); });

    return {
        get isOpen() { return target !== null; },
        open(next) {
            player.querySelectorAll<HTMLElement>(":popover-open").forEach(panel => panel.hidePopover());
            target = next;
            first = null;
            drawn = "";
            title.textContent = next.name;
            showSteps();
            strip.hidden = false;
            player.classList.add("player--sync");
            cancelAnimationFrame(frame);
            run();
            // the tempo panel lies above the strip, not over it
            player.style.setProperty("--over-bottom", `${strip.offsetHeight + 8}px`);
            changed();
        },
        close
    };
}
