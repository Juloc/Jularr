// The touch buttons of the play page, apart from the page (docs/plans/games.md, P5): which buttons a system has, which of them a point on the pad means, and which are held by all fingers together
// (tests/Jularr.Web.Tests/game-pad-logic.test.mjs). The numbers are EmulatorJS's (its own on-screen pad, emulator.js): 0 to 15 are a gamepad's buttons, 16 to 19 the left stick.

const up = 4, down = 5, left = 6, right = 7;
const cross = [up, down, left, right];
const key = (label, button) => ({ label, button });

const select = key("Select", 2);
const start = key("Start", 3);
const ab = [key("A", 8), key("B", 0)];
const xy = [key("X", 9), key("Y", 1)];
const lr = { left: [key("L", 10)], right: [key("R", 11)] };
const none = { left: [], right: [] };

const system = (face, shoulders = none, menu = [select, start], directions = cross) => ({ cross: directions, face, shoulders, menu });

// the first face button stands at the right (two), at the left of the arc (three) or is A (four)
const systems = {
    fceumm: system(ab),
    gambatte: system(ab),
    mgba: system(ab, lr),
    snes9x: system([...ab, ...xy], lr),
    melonds: system([...ab, ...xy], lr),
    // the games of the Nintendo 64 steer with the stick, so the cross is the stick; its C buttons have no place on the pad yet
    mupen64plus_next: system([key("A", 0), key("B", 1)], { left: [key("L", 10), key("Z", 12)], right: [key("R", 11)] }, [start], [19, 18, 17, 16]),
    beetle_vb: system(ab, lr),
    segaMD: system([key("A", 1), key("B", 0), key("C", 8)], none, [start]),
    genesis_plus_gx: system([key("2", 8), key("1", 0)], none, [start]),
    segaGG: system([key("2", 8), key("1", 0)], none, [start]),
    stella2014: system([key("●", 0)], none, [select, key("Reset", 3)]),
    handy: system(ab, { left: [key("Opt 1", 10)], right: [key("Opt 2", 11)] }, [start]),
    mednafen_pce: system([key("I", 8), key("II", 0)], none, [select, key("Run", 3)]),
    mednafen_ngp: system([key("B", 8), key("A", 0)], none, [key("Option", 3)]),
    mednafen_wswan: system(ab, none, [start])
};

/** The buttons of the system an emulator core plays: the cross (up, down, left, right), the face buttons, the shoulders of each side and the small buttons. */
export const padOf = core => Object.hasOwn(systems, core) ? systems[core] : system(ab);

export const minTarget = 44;

export const padSizes = ["small", "medium", "large"];

/** The size of the touch buttons is this device's own, kept in the browser per person. */
export const sizeKey = person => `jularr-game-pad-size:${person}`;

/** A kept size, or the middle one. */
export const sizeOf = kept => padSizes.includes(kept) ? kept : "medium";

/**
 * The buttons a point means. regions: { keys: [{ button, x, y, width, height }], cross: { x, y, radius, buttons: [up, down, left, right] } | null }, all in the same coordinates.
 * A small button counts over at least 44 px each way; where two reach the point, the nearer one. In the cross the middle is nothing and between two arms both are pressed.
 */
export function buttonsAt(regions, x, y) {
    let best = null;
    let nearest = Infinity;
    for (const area of regions.keys) {
        const dx = x - (area.x + area.width / 2);
        const dy = y - (area.y + area.height / 2);
        if (Math.abs(dx) > Math.max(area.width, minTarget) / 2 || Math.abs(dy) > Math.max(area.height, minTarget) / 2) continue;
        const distance = Math.hypot(dx, dy);
        if (distance < nearest) {
            nearest = distance;
            best = area.button;
        }
    }

    if (best !== null) return [best];
    const middle = regions.cross;
    if (!middle) return [];
    const dx = x - middle.x;
    const dy = y - middle.y;
    const far = Math.hypot(dx, dy);
    // a thumb may slide a little past the end of an arm
    if (far < middle.radius * 0.18 || far > middle.radius * 1.2) return [];
    // eight sectors of 45 degrees: a side counts while the point is within 67.5 degrees of its arm
    const slope = Math.tan(Math.PI / 8);
    const [upper, lower, before, after] = middle.buttons;
    const pressed = [];
    if (Math.abs(dy) > Math.abs(dx) * slope) pressed.push(dy < 0 ? upper : lower);
    if (Math.abs(dx) > Math.abs(dy) * slope) pressed.push(dx < 0 ? before : after);
    return pressed;
}

/** The buttons held by all fingers together. send(button, down) is called only when a button changes. */
export function createPadState(send) {
    const fingers = new Map();
    let held = new Set();

    function update() {
        const next = new Set([...fingers.values()].flat());
        for (const button of held) if (!next.has(button)) send(button, false);
        for (const button of next) if (!held.has(button)) send(button, true);
        held = next;
    }

    return {
        /** A finger is down and means these buttons (none while it is between buttons). */
        press(finger, buttons) {
            fingers.set(finger, buttons);
            update();
        },
        has: finger => fingers.has(finger),
        held: () => held,
        lift(finger) {
            if (fingers.delete(finger)) update();
        },
        /** Everything is let go; a finger still down means nothing until it is put down again. */
        releaseAll() {
            fingers.clear();
            update();
        }
    };
}
