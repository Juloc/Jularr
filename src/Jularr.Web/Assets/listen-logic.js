// The pure part of the player: what differs between the kinds of items, places over the parts of a file list, the sleep timer and the chapter at a place. No DOM, no time of its own; tested with node.

/** What the player offers per kind of item. Decided here only: an audiobook jumps 15/30 s and has chapters, speed and a sleep timer; music has shuffle, repeat and the heart. */
export const KINDS = {
    audiobook: { back: 15, forward: 30, chapters: true, speed: true, sleep: true, shuffle: false, repeat: false, heart: false },
    music: { back: 0, forward: 0, chapters: false, speed: false, sleep: false, shuffle: true, repeat: true, heart: true }
};

export const SPEEDS = [0.75, 1, 1.2, 1.25, 1.5, 1.75, 2];
export const SLEEP_MINUTES = [5, 10, 15, 30, 45, 60];
export const FADE_SECONDS = 10;

/** A queue of items ({ kind, ... }) and the one that plays. */
export const queueOf = (items, index = 0) => ({ items, index: Math.min(Math.max(index, 0), Math.max(items.length - 1, 0)) });
export const current = queue => queue.items[queue.index] ?? null;
export const kindOf = item => KINDS[item?.kind] ?? KINDS.audiobook;

/** The part that holds the place over the whole: the last one that starts at or before it (a part of unknown length counts as nothing, so the next one wins). */
export function partAt(parts, wholeMs) {
    let part = parts[0];
    for (const candidate of parts) if (candidate.offsetMs <= wholeMs) part = candidate;
    return { number: part?.number ?? 1, positionMs: Math.max(0, Math.round(wholeMs - (part?.offsetMs ?? 0))) };
}

export const wholeAt = (parts, number, positionMs) => (parts.find(part => part.number === number)?.offsetMs ?? 0) + Math.max(0, positionMs);
export const nextPart = (parts, number) => parts.find(part => part.number > number) ?? null;

/** The index of the chapter the place is in (the last that starts at or before it); -1 without chapters. */
export function chapterAt(chapters, wholeMs) {
    let found = chapters.length ? 0 : -1;
    for (let i = 0; i < chapters.length; i++) if (chapters[i].startMs <= wholeMs) found = i;
    return found;
}

/** Where a chapter ends: its own length, else the start of the next one, else the end of the whole. */
export function chapterEnd(chapters, index, totalMs) {
    const chapter = chapters[index];
    if (!chapter) return totalMs;
    if (chapter.durationMs) return chapter.startMs + chapter.durationMs;
    return chapters[index + 1]?.startMs ?? totalMs;
}

/** "Chapter back" goes to the start of this chapter once it has played three seconds, else to the one before; "on" to the next start, or nothing after the last. */
export function chapterTarget(chapters, wholeMs, step) {
    const index = chapterAt(chapters, wholeMs);
    if (index < 0) return null;
    if (step < 0) return wholeMs - chapters[index].startMs > 3000 || index === 0 ? chapters[index].startMs : chapters[index - 1].startMs;
    return chapters[index + 1]?.startMs ?? null;
}

export const clampPlace = (wholeMs, totalMs) => Math.max(0, totalMs ? Math.min(wholeMs, totalMs - 500) : wholeMs);

/** A sleep timer: "chapter" ends with the chapter the place is in, a number after that many minutes, anything else is off. */
export function sleepOf(choice, nowMs, chapters, wholeMs, totalMs) {
    if (choice === "chapter") return { choice, endPlaceMs: chapterEnd(chapters, chapterAt(chapters, wholeMs), totalMs) };
    const minutes = Number(choice);
    return minutes > 0 ? { choice: String(minutes), endsAt: nowMs + minutes * 60000 } : null;
}

/** The seconds of listening left until the timer stops the sound. */
export function sleepLeft(sleep, nowMs, wholeMs, rate) {
    if (!sleep) return Infinity;
    const ms = sleep.endsAt !== undefined ? sleep.endsAt - nowMs : (sleep.endPlaceMs - wholeMs) / (rate || 1);
    return Math.max(0, ms / 1000);
}

/** The share of the person's volume while the last seconds run out. */
export const fade = secondsLeft => secondsLeft >= FADE_SECONDS ? 1 : Math.max(0, secondsLeft / FADE_SECONDS);

/** How long the note a tab left on its way out counts more than the server: the page can ask for the place before the last report is stored. */
export const LEFT_MS = 60000;

/** The place to start a recording at: the tab's own note ({ id, place, time }) when it is of this recording, young and inside the whole; else the server's. */
export function resumePlace(note, assetId, serverMs, nowMs, totalMs) {
    const own = note && note.id === assetId && Number.isFinite(note.place) && note.place >= 0 && nowMs - note.time >= 0 && nowMs - note.time < LEFT_MS;
    return own && !(totalMs && note.place >= totalMs - 1000) ? note.place : serverMs;
}

/** 29:46 or 1:02:03. */
export function clock(ms) {
    const total = Math.max(0, Math.floor(ms / 1000)), h = Math.floor(total / 3600), m = Math.floor(total / 60) % 60, s = String(total % 60).padStart(2, "0");
    return h ? `${h}:${String(m).padStart(2, "0")}:${s}` : `${m}:${s}`;
}

/** Whole hours and whole minutes, rounded down, at least one minute while anything is left. */
export function hoursMinutes(ms) {
    const minutes = Math.max(ms > 0 ? 1 : 0, Math.floor(ms / 60000));
    return { h: Math.floor(minutes / 60), m: minutes % 60 };
}
