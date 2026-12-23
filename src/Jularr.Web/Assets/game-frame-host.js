// The page's side of the emulator frame (docs/plans/games.md, W1): it makes the sandboxed frame and exchanges messages with it (the frame's side is Game/frame.js).
// What comes back is foreign data: only messages of its own frame are taken, and only of a known kind, type and size.

const maxMemory = 16 * 1024 * 1024;
const maxState = 32 * 1024 * 1024;
const maxPicture = 512 * 1024;
const errors = ["load", "start", "memory", "state", "load-state", "command"];

const bytes = (value, max) => value instanceof ArrayBuffer && value.byteLength > 0 && value.byteLength <= max;

/** The message of the frame as a new object with the checked fields only, or null when it is not from this frame or not a known message. */
export function readFrameMessage(event, frameWindow) {
    // a sandboxed frame without an origin names it "null"; another page that got into the frame would not
    if (!frameWindow || event.source !== frameWindow || event.origin !== "null") return null;
    const message = event.data;
    if (!message || typeof message !== "object") return null;
    switch (message.kind) {
        case "ready":
        case "started":
            return { kind: message.kind };
        case "memory":
            return bytes(message.data, maxMemory) ? { kind: "memory", data: message.data } : null;
        case "state":
            if (!bytes(message.data, maxState)) return null;
            return { kind: "state", data: message.data, picture: bytes(message.picture, maxPicture) ? message.picture : null };
        case "paused":
            return typeof message.paused === "boolean" ? { kind: "paused", paused: message.paused, ended: message.ended === true } : null;
        case "input":
            return message.by === "key" || message.by === "touch" ? { kind: "input", by: message.by } : null;
        case "error":
            return errors.includes(message.code) ? { kind: "error", code: message.code } : null;
        default:
            return null;
    }
}

/**
 * Puts the emulator frame into `container`. `handlers` are optional functions by kind: started(), memory(data), state(data, picture), paused(paused), input(by), error(code).
 * Data and picture are ArrayBuffers, the picture a PNG or null.
 */
export function createGameFrame(container, handlers = {}) {
    const frame = document.createElement("iframe");
    frame.setAttribute("sandbox", "allow-scripts allow-pointer-lock");
    frame.setAttribute("allow", "gamepad; fullscreen; autoplay; screen-wake-lock");
    frame.src = "/game-frame";

    let ready = false;
    let waiting = null;
    let ended = null;
    // the frame has no origin, so no origin can be named as the target
    const post = (kind, data) => frame.contentWindow?.postMessage({ kind, ...data }, "*");

    function listen(event) {
        const message = readFrameMessage(event, frame.contentWindow);
        if (!message) return;
        if (message.kind === "ready") {
            ready = true;
            if (waiting) post("start", waiting);
            waiting = null;
            return;
        }
        if (message.kind === "memory") handlers.memory?.(message.data);
        else if (message.kind === "state") handlers.state?.(message.data, message.picture);
        else if (message.kind === "paused") handlers.paused?.(message.paused);
        else if (message.kind === "error") handlers.error?.(message.code);
        else if (message.kind === "input") handlers.input?.(message.by);
        else handlers.started?.();
        if (message.ended) ended?.();
    }

    function destroy() {
        window.removeEventListener("message", listen);
        frame.remove();
    }

    window.addEventListener("message", listen);
    container.append(frame);

    return {
        element: frame,
        /** Starts a ROM. game: { rom, fileName, core, language, memory, options: { volume } }; rom and memory are ArrayBuffers, memory may be missing. */
        start(game) {
            if (ready) post("start", game);
            else waiting = game;
        },
        /** Halts the game; the frame answers with paused. */
        pause: () => post("pause"),
        /** Lets the game run on. */
        resume: () => post("resume"),
        /** Asks for a save state; it arrives at the state handler. */
        saveState: () => post("save-state"),
        /** Puts a save state (ArrayBuffer) into the running game. */
        loadState: data => post("load-state", { data }),
        /** Replaces the save memory (ArrayBuffer) of the running game. */
        restoreMemory: data => post("restore-memory", { data }),
        /** Sets the volume, 0 to 1. */
        setVolume: volume => post("volume", { volume }),
        /** Switches fast forward on or off. */
        setFastForward: on => post("fast-forward", { on }),
        /** Presses a button of the first player (EmulatorJS numbers). */
        buttonDown: button => post("button-down", { button }),
        /** Binds the first player's buttons: { keyboard: { button: keyCode }, gamepad: { button: input } }. */
        setControls: controls => post("controls", controls),
        /** Lifts a button. */
        buttonUp: button => post("button-up", { button }),
        /** Ends the game: waits for the last save memory, then removes the frame. */
        async end(timeout = 3000) {
            if (ready) {
                const done = new Promise(resolve => { ended = resolve; });
                post("end");
                await Promise.race([done, new Promise(resolve => setTimeout(resolve, timeout))]);
            }
            destroy();
        },
        /** Removes the frame at once; save memory not yet reported is lost. */
        destroy
    };
}
