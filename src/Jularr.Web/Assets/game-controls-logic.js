// The controls of the retro games, apart from the page (docs/plans/games.md, P6): which buttons a system has, what they are bound to unless the person changed it, swapping, what is stored and how
// keys and gamepad inputs read (tests/Jularr.Web.Tests/game-controls-logic.test.mjs). Numbers and names are EmulatorJS's (emulator.js, gamepad.js).

import { padOf } from "./game-pad-logic.js";

/** The emulator's own defaults of the first player, by button number. */
export const defaults = {
    keyboard: {
        0: "x", 1: "s", 2: "v", 3: "enter", 4: "up arrow", 5: "down arrow", 6: "left arrow", 7: "right arrow", 8: "z", 9: "a", 10: "q", 11: "e", 12: "tab",
        16: "h", 17: "f", 18: "g", 19: "t"
    },
    gamepad: {
        0: "BUTTON_2", 1: "BUTTON_4", 2: "SELECT", 3: "START", 4: "DPAD_UP", 5: "DPAD_DOWN", 6: "DPAD_LEFT", 7: "DPAD_RIGHT", 8: "BUTTON_1", 9: "BUTTON_3",
        10: "LEFT_TOP_SHOULDER", 11: "RIGHT_TOP_SHOULDER", 12: "LEFT_BOTTOM_SHOULDER",
        16: "LEFT_STICK_X:+1", 17: "LEFT_STICK_X:-1", 18: "LEFT_STICK_Y:+1", 19: "LEFT_STICK_Y:-1"
    }
};

const range = (from, count, name) => Object.fromEntries(Array.from({ length: count }, (_, index) => [from + index, name(index)]));
const letters = "abcdefghijklmnopqrstuvwxyz";

/** The emulator's names of the keys, by key code. */
export const keyNames = {
    8: "backspace", 9: "tab", 13: "enter", 16: "shift", 17: "ctrl", 18: "alt", 19: "pause/break", 20: "caps lock", 27: "escape", 32: "space", 33: "page up", 34: "page down",
    35: "end", 36: "home", 37: "left arrow", 38: "up arrow", 39: "right arrow", 40: "down arrow", 45: "insert", 46: "delete",
    ...range(48, 10, index => String(index)),
    ...range(65, 26, index => letters[index]),
    91: "left window key", 92: "right window key", 93: "select key",
    ...range(96, 10, index => `numpad ${index}`),
    106: "multiply", 107: "add", 109: "subtract", 110: "decimal point", 111: "divide",
    ...range(112, 12, index => `f${index + 1}`),
    144: "num lock", 145: "scroll lock", 186: "semi-colon", 187: "equal sign", 188: "comma", 189: "dash", 190: "period", 191: "forward slash", 192: "grave accent",
    219: "open bracket", 220: "back slash", 221: "close braket", 222: "single quote"
};

// Escape, the F keys, the Windows and Cmd keys and the menu key belong to the page and the browser. Tab does too, but it is a default of the emulator: it is never
// taken by a press, only moved by a swap.
const reserved = new Set(["escape", "left window key", "right window key", "select key", ...Array.from({ length: 12 }, (_, index) => `f${index + 1}`)]);
const knownKeys = new Set(Object.values(keyNames).filter(name => !reserved.has(name)));

/** Whether a pressed key cannot be given to a button. */
export function refusedKey(event) {
    const name = keyNames[event.keyCode];
    return event.metaKey === true || name === "tab" || !knownKeys.has(name);
}

export const keyCodeOf = name => Number(Object.keys(keyNames).find(code => keyNames[code] === name) ?? 0);

const buttonNames = [
    "BUTTON_1", "BUTTON_2", "BUTTON_3", "BUTTON_4", "LEFT_TOP_SHOULDER", "RIGHT_TOP_SHOULDER", "LEFT_BOTTOM_SHOULDER", "RIGHT_BOTTOM_SHOULDER",
    "SELECT", "START", "LEFT_STICK", "RIGHT_STICK", "DPAD_UP", "DPAD_DOWN", "DPAD_LEFT", "DPAD_RIGHT"
];
const axisNames = ["LEFT_STICK_X", "LEFT_STICK_Y", "RIGHT_STICK_X", "RIGHT_STICK_Y"];
const knownInputs = new Set([...buttonNames, ...Array.from({ length: 32 }, (_, index) => `GAMEPAD_${index}`), ...axisNames.flatMap(axis => [`${axis}:+1`, `${axis}:-1`])]);
const known = { keyboard: knownKeys, gamepad: knownInputs };

/** The rows of a system: { button, direction } for the cross, { button, label } for the others, in the order of the dialog. */
export function rowsOf(core) {
    const pad = padOf(core);
    const directions = ["up", "down", "left", "right"].map((direction, index) => ({ button: pad.cross[index], direction }));
    return [...directions, ...[...pad.face, ...pad.shoulders.left, ...pad.shoulders.right, ...pad.menu].map(({ button, label }) => ({ button, label }))];
}

/** Stored entries ("button=name") as a map; what is unknown is left out. */
export function parseEntries(kind, entries) {
    const map = {};
    for (const entry of Array.isArray(entries) ? entries : []) {
        const found = /^(\d{1,2})=(.+)$/.exec(entry);
        if (found && Object.hasOwn(defaults[kind], found[1]) && known[kind].has(found[2])) map[found[1]] = found[2];
    }

    return map;
}

/** What the buttons of a system are bound to: the default, over it what is stored. */
export function effective(kind, core, entries) {
    const stored = parseEntries(kind, entries);
    return Object.fromEntries(rowsOf(core).map(({ button }) => [button, stored[button] ?? defaults[kind][button]]));
}

/** What of a map differs from the default, as the server stores it. */
export const difference = (kind, map) => Object.entries(map).filter(([button, name]) => name !== defaults[kind][button]).map(([button, name]) => `${button}=${name}`);

/** Gives a button its new key or input; another button of the system that had it gets the old one. */
export function assign(map, button, value) {
    const next = { ...map };
    for (const [other, name] of Object.entries(map)) if (name === value && other !== String(button)) next[other] = map[button];
    next[button] = value;
    return next;
}

const symbols = {
    "up arrow": "↑", "down arrow": "↓", "left arrow": "←", "right arrow": "→", "multiply": "Num *", "add": "Num +", "subtract": "Num -", "decimal point": "Num ,", "divide": "Num /",
    "semi-colon": ";", "equal sign": "=", "comma": ",", "dash": "-", "period": ".", "forward slash": "/", "grave accent": "`", "open bracket": "[", "back slash": "\\",
    "close braket": "]", "single quote": "'"
};
const titled = { "enter": "Enter", "shift": "Shift", "alt": "Alt", "tab": "Tab", "caps lock": "Caps", "pause/break": "Pause", "num lock": "Num", "scroll lock": "Scroll" };

/** A key as it is printed on it. words: the ones a language writes itself (space, ctrl, backspace, insert, delete, home, end, pageUp, pageDown). */
export function keyLabel(name, words) {
    const own = { "space": words.space, "ctrl": words.ctrl, "backspace": words.backspace, "insert": words.insert, "delete": words.delete, "home": words.home, "end": words.end, "page up": words.pageUp, "page down": words.pageDown };
    if (Object.hasOwn(own, name)) return own[name] ?? name;
    if (name.startsWith("numpad ")) return `Num ${name.slice(7)}`;
    return symbols[name] ?? titled[name] ?? name.toUpperCase();
}

/** "playstation", "xbox" (every other pad the browser knows the layout of) or "plain" (only numbers are known). */
export const padKind = pad => pad.mapping !== "standard" ? "plain" : /054c|playstation|dualshock|dualsense/i.test(pad.id) ? "playstation" : "xbox";

/** The name without the maker's numbers. */
export const padName = pad => pad.id.replace(/\s*\([^)]*(vendor|product|standard)[^)]*\)/gi, "").trim().slice(0, 40);

const xbox = { BUTTON_1: "A", BUTTON_2: "B", BUTTON_3: "X", BUTTON_4: "Y", LEFT_TOP_SHOULDER: "LB", RIGHT_TOP_SHOULDER: "RB", LEFT_BOTTOM_SHOULDER: "LT", RIGHT_BOTTOM_SHOULDER: "RT", LEFT_STICK: "LS", RIGHT_STICK: "RS" };
const playstation = { BUTTON_1: "✕", BUTTON_2: "○", BUTTON_3: "□", BUTTON_4: "△", LEFT_TOP_SHOULDER: "L1", RIGHT_TOP_SHOULDER: "R1", LEFT_BOTTOM_SHOULDER: "L2", RIGHT_BOTTOM_SHOULDER: "R2", LEFT_STICK: "L3", RIGHT_STICK: "R3", SELECT: "Share", START: "Options" };
const arrows = { "X:-1": "←", "X:+1": "→", "Y:-1": "↑", "Y:+1": "↓" };

/** A gamepad input as people know it. words: padUp, padDown, padLeft, padRight, view, menu, button ("… {n}"), leftStick, rightStick. */
export function gamepadLabel(input, kind, words) {
    const axis = /^(LEFT|RIGHT)_STICK_([XY]:[+-]1)$/.exec(input);
    if (axis) return `${axis[1] === "LEFT" ? words.leftStick : words.rightStick} ${arrows[axis[2]]}`;
    const extra = /^GAMEPAD_(\d+)$/.exec(input);
    const index = extra ? Number(extra[1]) : buttonNames.indexOf(input);
    const numbered = words.button.replace("{n}", index + 1);
    if (extra || kind === "plain") return numbered;
    const cross = { DPAD_UP: words.padUp, DPAD_DOWN: words.padDown, DPAD_LEFT: words.padLeft, DPAD_RIGHT: words.padRight };
    const shared = { ...cross, SELECT: words.view, START: words.menu };
    return (kind === "playstation" ? playstation[input] : xbox[input]) ?? shared[input] ?? numbered;
}

/** The inputs a gamepad holds now: its pressed buttons and the sticks pushed more than half. */
export function heldInputs(pad) {
    const held = [];
    pad.buttons.forEach((button, index) => { if (button.pressed) held.push(buttonNames[index] ?? `GAMEPAD_${index}`); });
    pad.axes.slice(0, axisNames.length).forEach((value, index) => { if (Math.abs(value) > 0.5) held.push(`${axisNames[index]}:${value > 0 ? "+1" : "-1"}`); });
    return held.filter(input => knownInputs.has(input));
}
