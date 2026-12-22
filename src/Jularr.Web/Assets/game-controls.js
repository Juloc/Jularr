// The controls of the play page (docs/plans/games.md, P6): what is stored for this system, the dialog "Tasten", the keys the controls card names, and what the emulator is told.
// What binds what and how it reads is game-controls-logic.js; every word comes from the server (data-words).

import { assign, defaults, difference, effective, gamepadLabel, heldInputs, keyCodeOf, keyLabel, keyNames, padKind, padName, refusedKey, rowsOf } from "./game-controls-logic.js";

const element = (tag, className, parent, text) => {
    const made = document.createElement(tag);
    made.className = className;
    if (text !== undefined) made.textContent = text;
    parent.append(made);
    return made;
};

export const connectedPad = () => [...(navigator.getGamepads?.() ?? [])].find(Boolean);

/**
 * call(method, path, body) goes to the page's doors. apply(controls) goes to the running game: { keyboard: { button: keyCode }, gamepad: { button: input } }.
 */
export function createControls(root, core, { call, apply }) {
    const dialog = root.querySelector("[data-play-dialog=\"controls\"]");
    const words = JSON.parse(dialog.dataset.words);
    const table = dialog.querySelector("[data-rows]");
    const note = dialog.querySelector("[data-note]");
    const rows = rowsOf(core);
    let stored = { keyboard: [], gamepad: [] };
    let waiting = null;
    let padOnly = false;
    let cells = [];
    let saving = Promise.resolve();
    let swallowed = 0;

    const maps = () => ({ keyboard: effective("keyboard", core, stored.keyboard), gamepad: effective("gamepad", core, stored.gamepad) });

    function tell() {
        const { keyboard, gamepad } = maps();
        apply({ keyboard: Object.fromEntries(Object.entries(keyboard).map(([button, name]) => [button, keyCodeOf(name)])), gamepad });
    }

    // the card names the keys of the buttons each of its rows stands for
    function card() {
        const keys = maps().keyboard;
        for (const field of root.querySelectorAll("[data-buttons]")) {
            const buttons = field.dataset.buttons.split(",");
            const arrows = buttons.join() === "4,5,6,7" && buttons.every(button => keys[button] === defaults.keyboard[button]);
            field.textContent = arrows ? words.arrows : buttons.map(button => keyLabel(keys[button] ?? "", words)).join(" · ");
        }
    }

    const rowName = row => row.direction ? words[row.direction] : row.label === "●" ? words.fire : row.label;

    function read(kind, name) {
        if (kind === "keyboard") return keyLabel(name, words);
        const pad = connectedPad();
        return gamepadLabel(name, pad ? padKind(pad) : "xbox", words);
    }

    function show() {
        const now = maps();
        for (const cell of cells) {
            const on = waiting?.cell === cell.element;
            const text = on ? words.press : read(cell.kind, now[cell.kind][cell.row.button]);
            cell.element.textContent = text;
            cell.element.classList.toggle("on", on);
            cell.element.setAttribute("aria-label", `${rowName(cell.row)}, ${cell.kind === "keyboard" ? words.keyboard : words.gamepad}: ${text}`);
        }
    }

    // built when it opens and when a gamepad comes or goes; a change of a key only rewrites the fields, so the focus stays
    function build() {
        stop();
        const pad = connectedPad();
        const columns = [...(padOnly ? [] : [["keyboard", words.keyboard]]), ...(pad ? [["gamepad", padName(pad) || words.gamepad]] : [])];
        table.replaceChildren();
        table.style.setProperty("--columns", columns.length);
        element("span", "", table);
        for (const [, title] of columns) element("span", "play-column", table, title);
        cells = [];
        for (const row of rows) {
            element("span", "play-button", table, rowName(row));
            for (const [kind] of columns) {
                const made = element("button", "play-cell", table);
                made.type = "button";
                const cell = { element: made, kind, row };
                made.addEventListener("click", () => waiting?.cell === made ? stop() : wait(cell));
                cells.push(cell);
            }
        }

        show();
    }

    function stop() {
        if (!waiting) return;
        cancelAnimationFrame(waiting.frame);
        waiting = null;
        note.textContent = "";
        show();
    }

    function wait(cell) {
        stop();
        note.textContent = "";
        cell.element.focus();
        waiting = { cell: cell.element, kind: cell.kind, button: cell.row.button, frame: 0 };
        if (cell.kind === "gamepad") watch();
        show();
    }

    // the first input that was not already held when the field started to wait
    function watch() {
        const holding = () => { const pad = connectedPad(); return pad ? heldInputs(pad) : []; };
        let before = holding();
        const look = () => {
            const now = holding();
            const fresh = now.find(input => !before.includes(input));
            if (fresh) return choose(fresh);
            before = before.filter(input => now.includes(input));
            waiting.frame = requestAnimationFrame(look);
        };
        waiting.frame = requestAnimationFrame(look);
    }

    function store(next, method) {
        stored = next;
        card();
        tell();
        show();
        const body = method === "PUT" ? new TextEncoder().encode(JSON.stringify(next)) : undefined;
        saving = saving.then(async () => {
            const answer = await call(method, "/controls", body);
            if (!answer?.ok) note.textContent = words.failed;
        });
    }

    function choose(value) {
        const { kind, button } = waiting;
        stop();
        const changed = assign(maps()[kind], button, value);
        store({ ...stored, [kind]: difference(kind, changed) }, "PUT");
    }

    function reset() {
        stop();
        note.textContent = "";
        // without the keyboard's column only the gamepad goes back
        if (padOnly && stored.keyboard.length) store({ keyboard: stored.keyboard, gamepad: [] }, "PUT");
        else store({ keyboard: [], gamepad: [] }, "DELETE");
    }

    // while a field waits, every key is its answer: the page, the dialog and the browser do not see it
    function key(event) {
        if (!waiting) return;
        event.preventDefault();
        event.stopPropagation();
        swallowed = event.keyCode;
        if (event.key === "Escape") return stop();
        if (waiting.kind !== "keyboard" || event.repeat) return;
        if (refusedKey(event)) {
            note.textContent = words.refused;
            return;
        }

        choose(keyNames[event.keyCode]);
    }

    // a space would press the field again when it is let go
    function lifted(event) {
        if (event.keyCode !== swallowed) return;
        swallowed = 0;
        event.preventDefault();
    }

    dialog.addEventListener("click", event => {
        const act = event.target.closest("[data-act]")?.dataset.act;
        if (act === "controls-reset") reset();
        else if (act === "controls-done") dialog.close();
    });
    dialog.addEventListener("cancel", event => {
        if (!waiting) return;
        event.preventDefault();
        stop();
    });

    card();

    return {
        /** Reads what is stored for this system. */
        async load() {
            const answer = await call("GET", "/controls");
            if (!answer?.ok) return;
            const found = await answer.json().catch(() => null);
            if (!found) return;
            stored = { keyboard: found.keyboard ?? [], gamepad: found.gamepad ?? [] };
            card();
        },
        /** Tells the running game what is bound. */
        tell,
        /** Opens the dialog; resolves when it is closed. onlyPad: the gamepad's column alone, as on a phone. */
        open(onlyPad = false) {
            padOnly = onlyPad;
            note.textContent = "";
            build();
            window.addEventListener("keydown", key, true);
            window.addEventListener("keyup", lifted, true);
            window.addEventListener("gamepadconnected", build);
            window.addEventListener("gamepaddisconnected", build);
            dialog.showModal();
            return new Promise(resolve => dialog.addEventListener("close", () => {
                stop();
                window.removeEventListener("keydown", key, true);
                window.removeEventListener("keyup", lifted, true);
                window.removeEventListener("gamepadconnected", build);
                window.removeEventListener("gamepaddisconnected", build);
                resolve();
            }, { once: true }));
        }
    };
}
