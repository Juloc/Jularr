// The touch buttons of the play page (docs/plans/games.md, P5): they stand in the page, not in the emulator frame. Which buttons and which point means which is game-pad-logic.js.

import { buttonsAt, createPadState, padOf } from "./game-pad-logic.js";

function element(tag, className, parent, text) {
    const made = document.createElement(tag);
    made.className = className;
    if (text) made.textContent = text;
    parent.append(made);
    return made;
}

/**
 * Fills `pad` with the buttons of `core`. send(button, down) goes to the game. `hidden()` says whether the buttons are put away (a gamepad or a keyboard is in use): a touch then only brings
 * them back, through show().
 */
export function createTouchPad(pad, core, { send, hidden, show }) {
    const buttons = padOf(core);
    const keys = [];
    const add = (entry, className, parent) => {
        const made = element("div", className, parent);
        element("span", "", made, entry.label);
        keys.push({ button: entry.button, element: made });
    };

    for (const side of ["left", "right"]) {
        const row = element("div", `tp-shoulders tp-${side}`, pad);
        for (const entry of buttons.shoulders[side]) add(entry, "tp-shoulder", row);
    }

    const cross = element("div", "tp-cross", pad);
    for (const part of ["tp-upright", "tp-across", "tp-hub"]) element("i", part, cross);
    const face = element("div", `tp-face tp-n${buttons.face.length}`, pad);
    buttons.face.forEach((entry, index) => add(entry, `tp-round tp-f${index}`, face));
    const menu = element("div", "tp-menu", pad);
    for (const entry of buttons.menu) add(entry, "tp-small", menu);

    const state = createPadState((button, down) => {
        send(button, down);
        for (const item of keys) if (item.button === button) item.element.classList.toggle("down", down);
        const arm = buttons.cross.indexOf(button);
        if (arm >= 0) cross.classList.toggle(["up", "down-arm", "left", "right"][arm], down);
    });

    function regions() {
        const box = cross.getBoundingClientRect();
        return {
            keys: keys.map(item => {
                const rect = item.element.getBoundingClientRect();
                return { button: item.button, x: rect.x, y: rect.y, width: rect.width, height: rect.height };
            }),
            cross: { x: box.x + box.width / 2, y: box.y + box.height / 2, radius: box.width / 2, buttons: buttons.cross }
        };
    }

    const meant = event => buttonsAt(regions(), event.clientX, event.clientY);

    pad.addEventListener("pointerdown", event => {
        event.preventDefault();
        if (hidden()) return show();
        state.press(event.pointerId, meant(event));
    });
    // on the window: a finger that leaves the buttons is still followed, and lifting it anywhere lets go
    window.addEventListener("pointermove", event => { if (state.has(event.pointerId)) state.press(event.pointerId, meant(event)); });
    window.addEventListener("pointerup", event => state.lift(event.pointerId));
    window.addEventListener("pointercancel", event => state.lift(event.pointerId));
    // the game keeps the keyboard, and a long or double tap neither selects, zooms nor opens a menu
    for (const type of ["touchstart", "touchend", "mousedown", "contextmenu", "selectstart"]) pad.addEventListener(type, event => event.preventDefault(), { passive: false });

    // turned, hidden or left: nothing stays pressed
    const release = () => state.releaseAll();
    matchMedia("(orientation: landscape)").addEventListener("change", release);
    document.addEventListener("visibilitychange", release);
    window.addEventListener("pagehide", release);

    return { releaseAll: release };
}
