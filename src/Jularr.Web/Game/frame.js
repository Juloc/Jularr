// The emulator's side of the play screen (docs/plans/games.md, W1). It runs in a sandboxed frame without an origin: it has no cookie, no storage and no way to the app.
// The page that frames it hands everything over by message and keeps what comes back (Assets/game-frame-host.js).
(() => {
    "use strict";

    // the frame has no origin of its own, but its address has the host's: only a page of the host may frame it
    const host = new URL(location.href).origin;
    const limit = 16 * 1024 * 1024;
    // a state is larger than what is stored (the page packs it): the Nintendo 64 needs more than 16 MiB
    const stateLimit = 32 * 1024 * 1024;
    const languages = {
        af: "af-FR", ar: "ar-AR", bn: "ben-BEN", de: "de-GER", el: "el-GR", es: "es-ES", fa: "fa-AF", hi: "hi-HI", it: "it-IT", ja: "ja-JA",
        jv: "jv-JV", ko: "ko-KO", pt: "pt-BR", ro: "ro-RO", ru: "ru-RU", tr: "tr-TR", vi: "vi-VN", zh: "zh-CN"
    };

    // reading them throws here, and EmulatorJS only asks whether they are there
    for (const name of ["localStorage", "sessionStorage"]) Object.defineProperty(window, name, { value: undefined, configurable: true });

    let emulator;
    let started = false;
    let asked = false;
    // what the page has last seen of the save memory
    let memory = null;
    // false while the given save memory is not in the game: nothing is reported then, so it can never overwrite the stored one
    let trusted = true;

    const send = (kind, data, transfer) => parent.postMessage({ kind, ...data }, host, transfer ?? []);
    const fail = code => send("error", { code });
    const same = (left, right) => !!left && left.length === right.length && left.every((value, index) => value === right[index]);
    const blank = bytes => (bytes[0] === 0 || bytes[0] === 255) && bytes.every(value => value === bytes[0]);
    const isBytes = value => value instanceof ArrayBuffer && value.byteLength > 0;

    function putFile(path, bytes) {
        const game = emulator.gameManager;
        let folder = "";
        for (const part of path.split("/").slice(0, -1).filter(Boolean)) {
            folder += "/" + part;
            if (!game.FS.analyzePath(folder).exists) game.FS.mkdir(folder);
        }
        game.FS.writeFile(path, bytes);
    }

    function writeMemory(bytes) {
        const path = emulator.gameManager.getSaveFilePath();
        if (!path) return false;
        putFile(path, bytes);
        emulator.gameManager.loadSaveFiles();
        memory = bytes.slice();
        return true;
    }

    function readMemory() {
        emulator.gameManager.saveSaveFiles();
        const bytes = emulator.gameManager.getSaveFile(false);
        return bytes?.length ? bytes.slice() : null;
    }

    function reportMemory() {
        if (!started || !trusted) return;
        try {
            const bytes = readMemory();
            if (!bytes || same(memory, bytes)) return;
            // an untouched memory is no save of the player; one that was emptied after it held something is
            const untouched = blank(bytes) && (!memory || blank(memory));
            memory = bytes;
            if (untouched) return;
            if (bytes.length > limit) return fail("memory");
            const copy = bytes.slice().buffer;
            send("memory", { data: copy }, [copy]);
        } catch {
            fail("memory");
        }
    }

    // A small PNG of the picture, or null: a state is kept without one.
    async function picture() {
        try {
            const png = await Promise.race([emulator.gameManager.screenshot(), new Promise(resolve => setTimeout(resolve, 3000, null))]);
            if (!png) return null;
            const image = await createImageBitmap(new Blob([png], { type: "image/png" }));
            const scale = Math.min(1, 320 / image.width);
            const canvas = document.createElement("canvas");
            canvas.width = Math.max(1, Math.round(image.width * scale));
            canvas.height = Math.max(1, Math.round(image.height * scale));
            canvas.getContext("2d").drawImage(image, 0, 0, canvas.width, canvas.height);
            const blob = await new Promise(resolve => canvas.toBlob(resolve, "image/png"));
            return blob ? await blob.arrayBuffer() : null;
        } catch {
            return null;
        }
    }

    async function saveState() {
        let state;
        try {
            state = emulator.gameManager.getState().slice().buffer;
        } catch {
            return fail("state");
        }
        if (state.byteLength > stateLimit) return fail("state");
        // a halted game draws nothing to take a picture of: the one of the moment it halted
        const image = emulator.paused ? still?.slice(0) ?? null : await picture();
        send("state", { data: state, picture: image }, image ? [state, image] : [state]);
    }

    function setVolume(value) {
        if (typeof value !== "number" || !(value >= 0 && value <= 1)) return;
        emulator.volume = value;
        emulator.setVolume(value);
    }

    // the page puts its touch buttons away for a keyboard and brings them back for a finger; here it hears neither, so the frame says it
    addEventListener("keydown", event => { if (!event.repeat) send("input", { by: "key" }); }, true);
    addEventListener("touchstart", () => send("input", { by: "touch" }), { capture: true, passive: true });

    // This frame has no origin, so the browser keeps nothing it loads. The page can: it is asked for the emulator's files. Null means: load it here.
    const wanted = new Map();
    let lastWanted = 0;

    function pageFile(path) {
        const id = ++lastWanted;
        return new Promise(resolve => {
            const end = data => { clearTimeout(timer); wanted.delete(id); resolve(isBytes(data) ? data : null); };
            const timer = setTimeout(end, 60000, null);
            wanted.set(id, end);
            send("file", { id, path });
        });
    }

    async function pageAddress(path, type) {
        const data = await pageFile(path);
        return data ? URL.createObjectURL(new Blob([data], { type })) : null;
    }

    // What the emulator downloads itself (the core, its report, the unpackers) is asked of the page first and read the way the emulator reads an answer.
    function fromPage(made) {
        const load = made.prototype.downloadFile;
        made.prototype.downloadFile = async function (path, progress, notWithPath, options) {
            const data = !notWithPath && typeof path === "string" && options?.method === "GET" ? await pageFile(this.config.dataPath + path) : null;
            if (!data) return load.call(this, path, progress, notWithPath, options);
            let value = data;
            if (options.responseType !== "arraybuffer") {
                value = new TextDecoder().decode(data);
                try {
                    value = JSON.parse(value);
                } catch {
                    // text that is no JSON stays text
                }
            }
            return { data: value, headers: { "content-length": String(data.byteLength) } };
        };
    }

    // EmulatorJS hears keys on its own element, not on the document: whenever the frame gets the keyboard, it goes there
    const takeKeys = () => emulator?.elements?.parent?.focus({ preventScroll: true });
    addEventListener("focus", takeKeys);

    // the picture of the halted game, and which pause or resume was asked last: one that overtakes the picture wins
    let still = null;
    let asks = 0;

    async function pause(on) {
        const ask = ++asks;
        if (on) {
            if (!emulator.paused) still = document.hidden ? null : await picture();
            if (ask !== asks) return;
            emulator.pause();
            reportMemory();
        } else {
            emulator.play();
        }
        send("paused", { paused: emulator.paused });
    }

    // The DS core reads its touch screen from the mouse; a finger on the picture presses, moves and lifts it like one.
    function touchAsMouse(screen) {
        let finger = null;
        const press = (type, touch) => touch.target.dispatchEvent(new MouseEvent(type, {
            bubbles: true, cancelable: true, view: window, clientX: touch.clientX, clientY: touch.clientY, screenX: touch.screenX, screenY: touch.screenY,
            button: 0, buttons: type === "mouseup" ? 0 : 1
        }));
        const follow = (event, type, ends) => {
            const touch = [...event.changedTouches].find(item => item.identifier === finger);
            if (!touch) return;
            event.preventDefault();
            press(type, touch);
            if (ends) finger = null;
        };
        screen.addEventListener("touchstart", event => {
            const touch = event.changedTouches[0];
            if (finger !== null || !(touch?.target instanceof HTMLCanvasElement)) return;
            finger = touch.identifier;
            event.preventDefault();
            press("mousemove", touch);
            press("mousedown", touch);
        }, { passive: false });
        screen.addEventListener("touchmove", event => follow(event, "mousemove", false), { passive: false });
        screen.addEventListener("touchend", event => follow(event, "mouseup", true), { passive: false });
        screen.addEventListener("touchcancel", event => follow(event, "mouseup", true), { passive: false });
    }

    // The loader makes the emulator and then fetches the core: hooks set here are in place before anything of the game runs.
    function hook(made, saved) {
        emulator = made;
        if (made.failedToStart) return fail("start");
        const startError = made.startGameError.bind(made);
        made.startGameError = message => {
            startError(message);
            fail("start");
        };
        made.on("saveDatabaseLoaded", () => {
            const run = made.Module.callMain;
            // callMain loads the ROM and returns before the first frame: the save memory goes in between
            made.Module.callMain = args => {
                // the DS core reads its own save file while it loads the ROM, so that one has to be there before
                if (saved && made.config.system === "melonds") putFile(`/data/saves/melonDS/${made.fileName.replace(/\.[^.]*$/, "")}.sav`, saved);
                const result = run.call(made.Module, args);
                if (saved) {
                    try {
                        trusted = writeMemory(saved);
                    } catch {
                        trusted = false;
                    }
                    if (!trusted) fail("memory");
                }
                return result;
            };
        });
        made.on("start", () => {
            started = true;
            if (!saved) {
                try {
                    memory = readMemory();
                } catch {
                    memory = null;
                }
            }
            setInterval(() => { if (!emulator.paused) reportMemory(); }, 5000);
            takeKeys();
            send("started", {});
        });
    }

    function start(message) {
        const { rom, fileName, core, language, options } = message;
        if (asked || !isBytes(rom) || typeof fileName !== "string" || typeof core !== "string" || !/^[A-Za-z0-9_]{1,32}$/.test(core)) return fail("load");
        const saved = isBytes(message.memory) && message.memory.byteLength <= limit ? new Uint8Array(message.memory) : null;
        if (message.memory && !saved) return fail("load");
        asked = true;

        // the name carries the extension, from which some cores know the system
        const name = fileName.split(/[\\/]/).pop().slice(-200) || "game";
        const volume = options?.volume;
        let made;
        Object.defineProperty(window, "EJS_emulator", { configurable: true, get: () => made, set: value => { made = value; hook(value, saved); } });
        let Emulator;
        Object.defineProperty(window, "EmulatorJS", { configurable: true, get: () => Emulator, set: value => { Emulator = value; fromPage(value); } });
        Object.assign(window, {
            EJS_player: "#game",
            EJS_core: core,
            EJS_gameUrl: URL.createObjectURL(new Blob([rom])),
            EJS_gameName: name,
            EJS_pathtodata: "/emulator/data/",
            EJS_language: languages[String(language ?? "").split("-")[0].toLowerCase()] ?? "en-US",
            EJS_disableAutoLang: false,
            EJS_startOnLoaded: true,
            EJS_disableDatabases: true,
            EJS_disableLocalStorage: true,
            EJS_volume: typeof volume === "number" && volume >= 0 && volume <= 1 ? volume : 0.5,
            EJS_backgroundColor: "#000",
            // Jularr's page brings the buttons; the save memory is read by this script
            EJS_defaultOptions: { "save-save-interval": "0", "virtual-gamepad": "disabled" }
        });
        if (core === "melonds") touchAsMouse(document.querySelector("#game"));
        load(window.EJS_language);
    }

    // The style sheet stays loaded from here: the frame's policy takes no blob address for it.
    async function load(language) {
        const data = "/emulator/data/";
        const [loaderAt, emulatorAt, wordsAt] = await Promise.all([
            pageAddress(data + "loader.js", "text/javascript"),
            pageAddress(data + "emulator.min.js", "text/javascript"),
            language === "en-US" ? null : pageAddress(`${data}localization/${language}.json`, "application/json")
        ]);
        window.EJS_paths = {};
        if (emulatorAt) window.EJS_paths["emulator.min.js"] = emulatorAt;
        if (wordsAt) window.EJS_paths[language] = wordsAt;
        const loader = document.createElement("script");
        loader.src = loaderAt ?? data + "loader.js";
        loader.addEventListener("error", () => fail("load"));
        document.body.append(loader);
    }

    // the emulator's own bindings, as they were before the first change
    let original;
    const inputName = /^[A-Z0-9_]{1,24}(:[+-]1)?$/;

    const bindings = (sent, fits) => Object.fromEntries(Object.entries(sent && typeof sent === "object" ? sent : {})
        .filter(([button, value]) => /^([0-9]|1[0-9])$/.test(button) && fits(value)));

    // What is given to a button leaves every other one: the emulator binds buttons this system does not show, too.
    function bind(message) {
        const keys = bindings(message.keyboard, code => Number.isInteger(code) && code > 0 && code < 256);
        const inputs = bindings(message.gamepad, name => typeof name === "string" && inputName.test(name));
        original ??= JSON.stringify(emulator.controls[0]);
        const player = JSON.parse(original);
        for (const control of Object.values(player)) {
            if (Object.values(keys).includes(control.value)) delete control.value;
            if (Object.values(inputs).includes(control.value2)) delete control.value2;
        }
        for (const [button, code] of Object.entries(keys)) (player[button] ??= {}).value = code;
        for (const [button, name] of Object.entries(inputs)) (player[button] ??= {}).value2 = name;
        emulator.controls[0] = player;
        // a gamepad button still held would be let go under its new meaning and stay pressed under the old one
        if (started) for (let button = 0; button < 20; button++) emulator.gameManager.simulateInput(0, button, 0);
    }

    const commands = {
        controls: message => bind(message),
        pause: () => pause(true),
        resume: () => pause(false),
        "save-state": () => saveState(),
        "load-state": message => {
            if (!isBytes(message.data) || message.data.byteLength > stateLimit) return fail("load-state");
            emulator.gameManager.loadState(new Uint8Array(message.data));
        },
        "restore-memory": message => {
            if (!isBytes(message.data) || message.data.byteLength > limit) return fail("memory");
            trusted = writeMemory(new Uint8Array(message.data));
            if (!trusted) fail("memory");
        },
        volume: message => setVolume(message.volume),
        "fast-forward": message => {
            emulator.isFastForward = message.on === true;
            emulator.gameManager.toggleFastForward(emulator.isFastForward ? 1 : 0);
        },
        "button-down": message => press(message.button, true),
        "button-up": message => press(message.button, false)
    };

    // EmulatorJS numbers the buttons 0 to 15; 16 to 23 are the stick directions, which take the full value
    function press(button, down) {
        if (!Number.isInteger(button) || button < 0 || button > 29) return;
        emulator.gameManager.simulateInput(0, button, down ? (button >= 16 && button <= 23 ? 0x7fff : 1) : 0);
    }

    addEventListener("message", async event => {
        if (event.source !== parent || event.origin !== host) return;
        const message = event.data;
        if (!message || typeof message.kind !== "string") return;
        if (message.kind === "start") return start(message);
        if (message.kind === "file") return wanted.get(message.id)?.(message.data);
        if (message.kind === "end") {
            if (started) {
                reportMemory();
                emulator.pause();
            }
            return send("paused", { paused: true, ended: true });
        }
        if (!started || !Object.hasOwn(commands, message.kind)) return;
        try {
            await commands[message.kind](message);
        } catch {
            fail({ "save-state": "state", "load-state": "load-state", "restore-memory": "memory" }[message.kind] ?? "command");
        }
    });

    send("ready", {});
})();
