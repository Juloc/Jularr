// The player's arithmetic, without a page: the order of the languages.
export interface Language { language: string | undefined; label: string; chosen: boolean }

/** The languages of the person (in the order given) and what runs now stand first, everything else is sorted by its name. An entry without a value stays where it is by being chosen or by the caller. */
export function splitLanguages<T extends Language>(options: T[], wanted: string[]): { near: T[]; more: T[] } {
    const rank = (option: T) => {
        const place = option.language ? wanted.indexOf(option.language) : -1;
        return place < 0 ? wanted.length : place;
    };
    const near = options.filter(option => option.chosen || rank(option) < wanted.length).sort((a, b) => rank(a) - rank(b));
    const more = options.filter(option => !near.includes(option)).sort((a, b) => a.label.localeCompare(b.label));
    return { near, more };
}

// Sound or subtitles against the picture, the same rule as in the TV app (AudioSync.kt, SubtitleSync.kt): video time v plays the track's own time (v - offset) * tempo.
export interface Timing { offsetMs: number; tempo: number }
export const Neutral: Timing = { offsetMs: 0, tempo: 1 };
export const AudioLimit = 10_000, SubtitleLimit = 600_000, MinTempo = 0.9, MaxTempo = 1.1, PointDistance = 60_000, NearLine = 5_000;
/** Off, 25 to 23.976, 23.976 to 25, 24 to 25, 25 to 24. */
export const Tempos = [1, 0.95904, 1.04271, 1.04167, 0.96];

export const videoTime = (trackMs: number, timing: Timing): number => trackMs / timing.tempo + timing.offsetMs;
export const trackTime = (videoMs: number, timing: Timing): number => (videoMs - timing.offsetMs) * timing.tempo;
export const moved = (timing: Timing, byMs: number, limit: number): Timing => ({ ...timing, offsetMs: Math.min(limit, Math.max(-limit, Math.round(timing.offsetMs + byMs))) });

/** The own value of the tempo moves on a grid of 0.1 %; a preset between two points steps to the next one. */
export function stepTempo(tempo: number, direction: number): number {
    const permille = tempo * 1000;
    const next = Math.abs(permille - Math.round(permille)) < 1e-6 ? Math.round(permille) + direction : direction > 0 ? Math.ceil(permille) : Math.floor(permille);
    return Math.min(MaxTempo, Math.max(MinTempo, next / 1000));
}

export interface Point { videoMs: number; timing: Timing }

/** The offset and tempo that hold for the whole film, from two places where the person made it fit. */
export function twoPoint(first: Point, second: Point, limit: number): Timing | "tooClose" | "doesNotFit" {
    const distance = second.videoMs - first.videoMs;
    if (Math.abs(distance) < PointDistance) return "tooClose";
    const firstTrack = trackTime(first.videoMs, first.timing), secondTrack = trackTime(second.videoMs, second.timing);
    const tempo = Math.round((secondTrack - firstTrack) / distance * 1_000_000) / 1_000_000;
    if (tempo < MinTempo || tempo > MaxTempo) return "doesNotFit";
    const offsetMs = Math.round(first.videoMs - firstTrack / tempo);
    return Math.abs(offsetMs) > limit ? "doesNotFit" : { offsetMs, tempo };
}

/** "This line starts now": the line closest to now begins now. Null when none is near, so that a press never moves the subtitles by many seconds. */
export function lineStartsNow(starts: number[], videoMs: number, timing: Timing): Timing | null {
    const at = trackTime(videoMs, timing);
    const line = starts.reduce<number | null>((best, start) => best === null || Math.abs(start - at) < Math.abs(best - at) ? start : best, null);
    if (line === null || Math.abs(videoTime(line, timing) - videoMs) > NearLine) return null;
    const offsetMs = Math.round(videoMs - line / timing.tempo);
    return Math.abs(offsetMs) > SubtitleLimit ? null : { ...timing, offsetMs };
}

/** "+200 ms", and from a full second on in seconds, "−7,36 s". */
export function offsetText(offsetMs: number, locale?: string): string {
    const sign = offsetMs > 0 ? "+" : offsetMs < 0 ? "\u2212" : "";
    const size = Math.abs(offsetMs);
    return sign + (size < 1_000 ? `${size} ms` : `${(size / 1_000).toLocaleString(locale, { minimumFractionDigits: 2, maximumFractionDigits: 2 })} s`);
}

/** What a person types: seconds with a comma or a point, or milliseconds with "ms"; null for anything else. */
export function typedOffset(words: string): number | null {
    const clean = words.trim().replace("\u2212", "-").replace(",", ".");
    const found = /^([+-]?\d+(?:\.\d+)?)\s*(ms|s)?$/i.exec(clean);
    return found ? Math.round(Number(found[1]) * (found[2]?.toLowerCase() === "ms" ? 1 : 1_000)) : null;
}
