// How the person likes the lines of the subtitles, kept in this browser. The choices and what a press does with them match the TV app (SubtitleAppearance.kt).
import type { SubtitleLines } from "./SubtitleLines";

export const Choices = {
    font: ["plain", "serif", "typewriter"],
    color: ["white", "yellow", "grey", "green", "blue"],
    background: ["none", "light", "dark", "black"],
    edge: ["none", "shadow", "outline"],
    secondPlace: ["above", "top"],
    secondColor: ["white", "yellow", "grey", "green", "blue"]
} as const;
// Percent of the usual size, percent of the picture's height from its lower edge, and percent of its width from the middle.
export const Ranges = { size: [50, 200], height: [0, 80], side: [-40, 40], secondSize: [50, 200] } as const;

export type Field = keyof typeof Choices;
export interface Look {
    size: number; font: string; color: string; background: string; edge: string; height: number; side: number; bold: boolean;
    secondPlace: string; secondSize: number; secondColor: string;
}
export const Usual: Look = { size: 100, font: "plain", color: "white", background: "none", edge: "shadow", height: 3, side: 0, bold: false, secondPlace: "above", secondSize: 80, secondColor: "yellow" };

/** The stored look; what is missing or unknown is the usual one. */
export function readLook(stored: string | null): Look {
    let saved: Record<string, unknown> = {};
    try { saved = JSON.parse(stored ?? "{}") ?? {}; } catch { /* a spoiled value counts as none */ }
    const look: Look = { ...Usual, bold: saved.bold === true };
    for (const field of Object.keys(Choices) as Field[]) if ((Choices[field] as readonly unknown[]).includes(saved[field])) look[field] = saved[field] as string;
    for (const field of Object.keys(Ranges) as (keyof typeof Ranges)[]) {
        const value = saved[field];
        if (typeof value === "number" && Number.isFinite(value)) look[field] = Math.min(Ranges[field][1], Math.max(Ranges[field][0], value));
    }
    return look;
}

/** The next value in a direction; the ends stay. */
export function stepLook(look: Look, field: Field, by: number): Look {
    const all: readonly string[] = Choices[field];
    return { ...look, [field]: all[Math.min(all.length - 1, Math.max(0, all.indexOf(look[field]) + by))] };
}

/** "Reset": the second subtitle's look stays. */
export function resetLook(look: Look): Look {
    return { ...Usual, secondPlace: look.secondPlace, secondSize: look.secondSize, secondColor: look.secondColor };
}

// A round contour is the same letter drawn many times around itself: hard shadows on a circle, and a second ring inside so that nothing shines through.
function ring(radius: number, steps: number): string[] {
    return Array.from({ length: steps }, (_, step) => {
        const angle = step * 2 * Math.PI / steps;
        const at = (value: number) => `${Math.round(value * radius * 10_000) / 10_000}em`;
        return `${at(Math.cos(angle))} ${at(Math.sin(angle))} 0 #000`;
    });
}

const Colors: Record<string, string> = { white: "#fff", yellow: "#ffe45c", grey: "#c4c4c4", green: "#8ef0a0", blue: "#94d2ff" };
const Fonts: Record<string, string> = { plain: "inherit", serif: "Georgia, 'Times New Roman', serif", typewriter: "'Courier New', Courier, monospace" };
const Backgrounds: Record<string, string> = { none: "transparent", light: "rgb(0 0 0 / 0.35)", dark: "rgb(0 0 0 / 0.65)", black: "#000" };
const Edges: Record<string, string> = {
    none: "none",
    shadow: "0.06em 0.08em 0.12em #000",
    outline: [...ring(0.08, 32), ...ring(0.04, 16)].join(", ")
};

/** The custom properties the lines are drawn with. */
export function lookStyle(look: Look): Record<string, string> {
    return {
        "--sub-size": String(look.size / 100), "--sub-font": Fonts[look.font], "--sub-color": Colors[look.color], "--sub-back": Backgrounds[look.background], "--sub-edge": Edges[look.edge],
        "--sub-height": String(look.height), "--sub-side": String(look.side), "--sub-weight": look.bold ? "700" : "400", "--sub2-size": String(look.secondSize / 100), "--sub2-color": Colors[look.secondColor]
    };
}

const Key = "jularr.player.subtitle-look";

/** The panel "Look": every change shows at once on the lines over the picture, with an example line while it is open. */
export function lookPanel(player: HTMLElement, lines: SubtitleLines): void {
    const box = player.querySelector<HTMLElement>("[data-role=lines]");
    if (!box) return;
    let stored: string | null = null;
    try { stored = localStorage.getItem(Key); } catch { /* Storage is optional. */ }
    let look = readLook(stored);
    const panel = player.querySelector<HTMLElement>("#player-look");
    const word = (name: string) => player.querySelector(`[data-look-word="${name}"]`)?.textContent ?? "";
    const sideText = (value: number) => value === 0 ? word("side.middle") : word(value < 0 ? "side.left" : "side.right").replace("{0}", String(Math.abs(value)));

    const show = () => {
        for (const [name, value] of Object.entries(lookStyle(look))) box.style.setProperty(name, value);
        box.dataset.second = look.secondPlace;
        for (const field of Object.keys(Choices) as Field[]) {
            const target = panel?.querySelector(`[data-shows="look-${field}"]`);
            if (target) target.textContent = word(`${field.endsWith("Color") || field === "color" ? "color" : field}.${look[field]}`);
        }
        panel?.querySelectorAll<HTMLInputElement>("input[type=range][data-look]").forEach(input => {
            const value = look[input.dataset.look as keyof typeof Ranges];
            input.value = String(value);
            const share = (value - Number(input.min)) * 100 / (Number(input.max) - Number(input.min));
            input.style.setProperty("--p", `${share}%`);
            const number = input.parentElement?.querySelector<HTMLElement>("[data-over-number]");
            if (number) number.textContent = input.dataset.look === "side" ? sideText(value) : `${value}${number.dataset.overNumber}`;
            // the middle of "beside" is marked on its line, which fills from no end
            if (input.dataset.look === "side") input.style.setProperty("--groove", "linear-gradient(to right, transparent calc(50% - 1px), var(--text) 0 calc(50% + 1px), transparent 0), var(--slider-rail)");
        });
        const bold = panel?.querySelector<HTMLInputElement>("input[data-look=bold]");
        if (bold) bold.checked = look.bold;
    };
    const change = (next: Look) => {
        look = next;
        show();
        try { localStorage.setItem(Key, JSON.stringify(look)); } catch { /* Storage is optional. */ }
    };

    panel?.addEventListener("input", event => {
        const input = event.target as HTMLInputElement;
        if (!input.dataset.look) return;
        let value: number | boolean = input.type === "checkbox" ? input.checked : Number(input.value);
        // near the middle a finger means the middle
        if (input.dataset.look === "side" && Math.abs(value as number) <= 2) value = 0;
        change({ ...look, [input.dataset.look]: value });
        // the kit writes the slider's plain number after this; the words stand again afterwards
        if (input.dataset.look === "side") requestAnimationFrame(show);
    });
    panel?.addEventListener("click", event => {
        const key = (event.target as Element).closest<HTMLElement>("[data-look-field], [data-look-reset]");
        if (!key) return;
        change(key.dataset.lookField ? stepLook(look, key.dataset.lookField as Field, Number(key.dataset.by)) : resetLook(look));
    });
    panel?.addEventListener("toggle", () => lines.sample(panel.matches(":popover-open") ? [panel.dataset.example ?? "", panel.dataset.exampleSecond ?? ""] : null));
    show();
}
