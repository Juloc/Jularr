// The play page's script (docs/plans/games.md, P4): it fetches the ROM and the save memory, runs the emulator frame, and keeps what comes back through the page's doors.
// Every word it shows was written by the server; it only shows and hides.

import { connectedPad, createControls } from "./game-controls.js";
import { padName } from "./game-controls-logic.js";
import { createGameFrame } from "./game-frame-host.js";
import { createMemoryKeeper, createPlayClock, isGzip, keptKey, maxPictureBytes, maxStateBytes, shouldKeepAutomaticState } from "./game-play-logic.js";
import { sizeKey, sizeOf } from "./game-pad-logic.js";
import { createTouchPad } from "./game-touch.js";

const root = document.querySelector("[data-game-play]");
if (root) start(root);

function start(root) {
    const { asset, person, token, core, file } = root.dataset;
    const door = `/play/${asset}`;
    const one = (selector, inside = root) => inside.querySelector(selector);
    const stage = one("[data-stage]");
    const status = one("[data-status]");
    const [width, height] = root.dataset.ratio.split("/").map(Number);
    stage.style.setProperty("--w", width);
    stage.style.setProperty("--h", height);

    let started = false;
    let paused = false;
    let fast = false;
    let leaving = false;
    let wantedState = null;
    let asking = Promise.resolve();

    // a phone or a tablet: the fingers are the gamepad
    const coarse = matchMedia("(pointer: coarse)").matches;
    let touch = null;

    // ---- the doors ----

    async function call(method, path, body, cache = "no-store") {
        try {
            const headers = method === "GET" ? {} : { "X-Base-Token": token };
            // a small body still arrives when the page is being left
            const keepalive = method !== "GET" && (body?.byteLength ?? 0) < 60_000;
            const answer = await fetch(door + path, { method, headers, body, keepalive, credentials: "same-origin", cache });
            return answer;
        } catch {
            return null;
        }
    }

    async function json(method, path, body) {
        const answer = await call(method, path, body);
        return answer?.ok ? answer.json() : null;
    }

    // ---- what this browser keeps until the server has it ----

    const database = new Promise(resolve => {
        try {
            const open = indexedDB.open("jularr-game-saves", 1);
            open.onupgradeneeded = () => open.result.createObjectStore("unsent");
            open.onsuccess = () => resolve(open.result);
            open.onerror = () => resolve(null);
        } catch {
            resolve(null);
        }
    });

    async function inStore(mode, run) {
        const db = await database;
        if (!db) return null;
        return new Promise(resolve => {
            try {
                const transaction = db.transaction("unsent", mode);
                const request = run(transaction.objectStore("unsent"));
                transaction.oncomplete = () => resolve(request.result ?? null);
                transaction.onabort = transaction.onerror = () => resolve(null);
            } catch {
                resolve(null);
            }
        });
    }

    const keeper = createMemoryKeeper({
        person, asset,
        store: {
            get: key => inStore("readonly", store => store.get(key)),
            put: (key, value) => inStore("readwrite", store => store.put(value, key)),
            remove: key => inStore("readwrite", store => store.delete(key))
        },
        send: (data, basedOn) => json("PUT", `/memory?basedOn=${basedOn}`, data)
    });
    const clock = createPlayClock(() => performance.now());

    // ---- what the page shows ----

    const act = name => one(`[data-act="${name}"]`);
    const button = name => one("button", act(name));
    const banner = (name, shown) => { const notice = one(`[data-notice="${name}"]`); if (notice) notice.hidden = !shown; };
    let toastEnd = 0;

    function toast(word) {
        const toasts = one("[data-toast]");
        for (const line of toasts.children) line.hidden = line.dataset.word !== word;
        toasts.hidden = false;
        clearTimeout(toastEnd);
        toastEnd = setTimeout(() => { toasts.hidden = true; }, 4000);
    }

    function show() {
        act("pause").hidden = paused;
        act("resume").hidden = !paused;
        for (const name of ["pause", "resume", "save", "faster", "menu", "keys"]) button(name).disabled = !started;
        button("faster").setAttribute("aria-pressed", String(fast));
        clock.set(started && !paused && document.visibilityState === "visible" && !keeper.stopped);
    }

    // one dialog at a time; the answer is the act of the button pressed, or null for Escape
    function ask(name, prepare) {
        const answer = asking.then(() => new Promise(resolve => {
            const dialog = one(`[data-play-dialog="${name}"]`);
            prepare?.(dialog);
            const end = value => {
                dialog.removeEventListener("click", click);
                dialog.removeEventListener("cancel", cancel);
                dialog.removeEventListener("keydown", key);
                dialog.close();
                resolve(value);
            };
            const click = event => {
                const pressed = event.target.closest("[data-act]");
                if (pressed) end(pressed.dataset.act);
            };
            // the question about two saves must be answered
            const cancel = event => { event.preventDefault(); if (name !== "conflict") end(null); };
            const key = event => { if (event.key === "Enter" && event.target.matches("input")) { event.preventDefault(); end("ok"); } };
            dialog.addEventListener("click", click);
            dialog.addEventListener("cancel", cancel);
            dialog.addEventListener("keydown", key);
            dialog.showModal();
        }));
        asking = answer.catch(() => {});
        return answer;
    }

    // the server's list, as the server draws it
    async function refreshSaves() {
        try {
            const answer = await fetch(location.href, { credentials: "same-origin", cache: "no-store" });
            if (!answer.ok) return;
            const fresh = new DOMParser().parseFromString(await answer.text(), "text/html").querySelector("[data-saves]");
            if (fresh) one("[data-saves]").replaceChildren(...[...fresh.childNodes].map(node => document.adoptNode(node)));
        } catch {
            // the list stays as it was
        }
    }

    // ---- save memory ----

    function memoryResult(result) {
        if (result.state === "unsent") banner("unsent", true);
        else if (result.state === "saved") banner("unsent", false);
        else if (result.state === "conflict") conflict(result.entryId);
    }

    /** Another device went on: the game halts and the person says which save it goes on with. */
    async function conflict(entryId) {
        const running = started;
        closeSheet(false);
        if (running) frame.pause();
        clock.set(false);
        if (document.fullscreenElement) await document.exitFullscreen().catch(() => {});
        for (;;) {
            if (await ask("conflict") === "other") {
                if (!running) return;
                leaving = true;
                location.reload();
                return;
            }
            const restored = await json("POST", `/saves/entries/${entryId}/current`);
            if (restored) {
                keeper.goOn(restored.revision);
                refreshSaves();
                if (running) resume();
                return;
            }
            toast("save-failed");
        }
    }

    // ---- states ----

    const pipe = async (bytes, stream) => new Uint8Array(await new Response(new Blob([bytes]).stream().pipeThrough(stream)).arrayBuffer());
    const pack = bytes => pipe(bytes, new CompressionStream("gzip"));
    const unpack = async bytes => isGzip(bytes) ? pipe(bytes, new DecompressionStream("gzip")) : bytes;

    let stateLine = Promise.resolve();

    function takeState() {
        const taken = stateLine.then(() => new Promise(resolve => {
            const end = value => { clearTimeout(timer); wantedState = null; resolve(value); };
            const timer = setTimeout(end, 8000, null);
            wantedState = end;
            frame.saveState();
        }));
        stateLine = taken.catch(() => {});
        return taken;
    }

    /** Stores the state of the running game; true when the server took it. */
    async function keepState(automatic) {
        if (!started || keeper.stopped) return false;
        const state = await takeState();
        if (!state) {
            toast("save-failed");
            return false;
        }
        const data = await pack(new Uint8Array(state.data));
        if (data.byteLength > maxStateBytes) {
            toast("too-large");
            return false;
        }
        const picture = state.picture && state.picture.byteLength <= maxPictureBytes ? new Uint8Array(state.picture) : new Uint8Array(0);
        const body = new Uint8Array(picture.byteLength + data.byteLength);
        body.set(picture);
        body.set(data, picture.byteLength);
        const answer = await call("POST", `/states?picture=${picture.byteLength}&automatic=${automatic}`, body);
        if (!answer?.ok) {
            const problem = answer ? await answer.json().catch(() => null) : null;
            toast(problem?.title === "save_state_limit" ? "limit" : "save-failed");
            return false;
        }
        refreshSaves();
        return true;
    }

    // keepNow: what runs now is stored as the automatic state first; the state the page was opened with is loaded without it, so nothing is written for the address alone
    async function load(entryId, keepNow = true) {
        if (!started) return;
        const answer = await call("GET", `/saves/entries/${entryId}/data`);
        if (!answer?.ok) return toast("load-failed");
        let data;
        try {
            data = await unpack(new Uint8Array(await answer.arrayBuffer()));
        } catch {
            return toast("load-failed");
        }
        if (keepNow) await keepState(true);
        resume();
        frame.loadState(data.buffer);
    }

    // the state named by ?state= in the address, once; a restart or a reload starts without it
    let startState = root.dataset.startState;
    if (startState) history.replaceState(history.state, "", location.pathname);

    // ---- play time ----

    function report(least) {
        clock.set(started && !paused && document.visibilityState === "visible" && !keeper.stopped);
        const seconds = clock.take(least);
        if (seconds > 0) call("POST", `/play-time?seconds=${seconds}`);
    }

    // ---- the game ----

    function focusGame() {
        frame.element.focus({ preventScroll: true });
    }

    function resume() {
        frame.resume();
        focusGame();
    }

    const frame = createGameFrame(one("[data-screen]"), {
        started() {
            started = true;
            controls.tell();
            status.hidden = true;
            show();
            focusGame();
            if (startState) load(startState, false);
            startState = null;
        },
        memory: data => keeper.write(new Uint8Array(data)).then(memoryResult),
        state: (data, picture) => wantedState?.({ data, picture }),
        paused(isPaused) {
            paused = isPaused;
            if (isPaused) touch?.releaseAll();
            report(1);
            show();
        },
        input: by => by === "key" ? putAway() : bringBack(),
        error(code) {
            if (code === "state") wantedState?.(null);
            else if (code === "load-state") toast("load-failed");
            else if (code === "memory") toast("save-failed");
            else if (!started) failed();
        }
    });
    frame.element.title = one(".play-name").textContent;
    const controls = createControls(root, core, { call, apply: bound => frame.setControls(bound) });
    const controlsKnown = controls.load();

    /** The dialog "Tasten": the game is halted while it is open and goes on after, unless the person had halted it. */
    async function changeControls(onlyPad) {
        const halted = paused;
        touch?.releaseAll();
        frame.pause();
        await controls.open(onlyPad);
        if (!halted && !leaving) resume();
    }

    // ---- the touch buttons ----

    const bringBack = () => root.classList.remove("no-pad");

    function putAway() {
        if (!touch || root.querySelector("dialog[open]")) return;
        touch.releaseAll();
        root.classList.add("no-pad");
    }

    if (coarse) {
        touch = createTouchPad(one("[data-touch]"), core, {
            send: (pressed, down) => { if (started) down ? frame.buttonDown(pressed) : frame.buttonUp(pressed); },
            hidden: () => root.classList.contains("no-pad"),
            show: bringBack
        });
        // a connected gamepad or the first key put the buttons away, a finger brings them back
        document.addEventListener("keydown", putAway);
        window.addEventListener("gamepadconnected", putAway);
        document.addEventListener("pointerdown", event => { if (event.pointerType === "touch") bringBack(); });
    }

    function failed() {
        status.hidden = true;
        banner("failed", true);
    }

    async function boot() {
        // The ROM waits for nothing: it comes while the save memory is read. The browser keeps it and asks with its mark, so the server checks the right every time.
        const romComing = call("GET", "/rom", undefined, "no-cache").then(answer => answer?.ok ? answer.arrayBuffer() : null).catch(() => null);
        const kept = await keeper.sendKept();
        if (kept.state === "conflict") await conflict(kept.entryId);
        let memory = kept.state === "unsent" ? kept.data : null;
        if (kept.state === "unsent") banner("unsent", true);
        else {
            const stored = await call("GET", "/memory");
            // without the stored memory the game would start empty and write over it
            if (!stored?.ok) return failed();
            if (stored.status === 200) {
                memory = new Uint8Array(await stored.arrayBuffer());
                keeper.loaded(memory, Number(stored.headers.get("X-Revision")));
            }
        }
        const rom = await romComing;
        if (!rom) return failed();
        await controlsKnown;
        frame.start({
            rom, fileName: file, core, language: document.documentElement.lang,
            memory: memory ? memory.slice().buffer : undefined, options: { volume: one("[data-volume]").value / 100 }
        });
    }

    // ---- leaving ----

    /** What has to be kept before the person goes: the automatic state, the last memory, the play time. */
    async function leave() {
        leaving = true;
        if (!started) return;
        if (shouldKeepAutomaticState(clock.playedMs, keeper.stopped)) await keepState(true);
        report(1);
        await frame.end();
        await keeper.idle();
    }

    // ---- what the person does ----

    // ---- the pause sheet of a phone ----

    const sheet = one("[data-pause]");
    const toasts = one("[data-toast]");
    let stayPaused = false;

    // "all" is the whole list with rename, delete and earlier versions, else the newest states
    const showAll = all => sheet.classList.toggle("all", all);

    function openSheet() {
        if (sheet.open) return;
        // over a question the sheet would hide it: halting is enough then
        if (!started || leaving || root.querySelector("dialog[open]")) return frame.pause();
        touch?.releaseAll();
        frame.pause();
        showAll(false);
        stayPaused = false;
        // a message has to stand above the sheet
        sheet.append(toasts);
        sheet.showModal();
    }

    // A click comes only from the first finger: while another holds a button, the pause button is heard by its press. The click stays for keyboard and screen reader;
    // the finger that pressed makes none, so the sheet opens once.
    const menu = one('[data-act="menu"]');
    menu.addEventListener("pointerdown", event => {
        if (event.pointerType !== "mouse") openSheet();
    });
    menu.addEventListener("touchend", event => event.preventDefault(), { passive: false });

    function closeSheet(goOn) {
        if (!sheet.open) return;
        stayPaused = !goOn;
        sheet.close();
    }

    // however it closes (the button, Escape, the back gesture): the game goes on
    sheet.addEventListener("close", () => {
        root.append(toasts);
        if (!stayPaused && !leaving) resume();
    });
    sheet.addEventListener("cancel", event => {
        if (!sheet.classList.contains("all")) return;
        event.preventDefault();
        showAll(false);
    });

    /** The game starts again as on a first visit: what runs now is kept as the automatic state first. */
    async function restart() {
        if (await ask("restart") !== "ok" || !await keepState(true)) return;
        leaving = true;
        report(1);
        await frame.end();
        await keeper.idle();
        location.reload();
    }

    if (coarse) {
        one("[data-sheet-saves]").append(one("[data-saves]"));
        one("[data-sheet-sound]").append(one("[data-volume]"));
    }

    // ---- the size of the touch buttons ----

    const sizes = one("[data-play-dialog=\"size\"]");

    // a browser that keeps nothing still plays, in the middle size
    function keptSize() {
        try {
            return sizeOf(localStorage.getItem(sizeKey(person)));
        } catch {
            return "medium";
        }
    }

    function showSize(size) {
        root.dataset.padSize = size;
        for (const choice of sizes.querySelectorAll("[data-size]")) choice.setAttribute("aria-pressed", String(choice.dataset.size === size));
        one("[data-size-name]").textContent = one(`[data-size="${size}"]`, sizes).textContent;
    }

    const showPadKeys = () => { one("[data-act=\"pad-keys\"]", sizes).hidden = !connectedPad(); };

    // from the pause sheet and back to it; the game stays halted
    function openSize() {
        closeSheet(false);
        showPadKeys();
        sizes.showModal();
    }

    showSize(keptSize());
    sizes.addEventListener("click", async event => {
        const size = event.target.closest("[data-size]")?.dataset.size;
        if (size) {
            showSize(size);
            try {
                localStorage.setItem(sizeKey(person), size);
            } catch {
                // kept for this visit only
            }
        }

        const act = event.target.closest("[data-act]")?.dataset.act;
        if (act === "size-done") sizes.close();
        else if (act === "pad-keys") {
            await controls.open(true);
            showPadKeys();
        }
    });
    sizes.addEventListener("close", () => { if (!leaving) openSheet(); });
    window.addEventListener("gamepadconnected", showPadKeys);
    window.addEventListener("gamepaddisconnected", showPadKeys);

    root.addEventListener("click", async event => {
        const pressed = event.target.closest("[data-act]");
        if (!pressed || pressed.closest("[data-play-dialog]")) return;
        switch (pressed.dataset.act) {
            case "pause": frame.pause(); break;
            case "resume": resume(); break;
            case "save":
                if (await keepState(false)) toast("saved");
                focusGame();
                break;
            case "faster":
                fast = !fast;
                frame.setFastForward(fast);
                show();
                focusGame();
                break;
            case "fullscreen":
                await stage.requestFullscreen?.().catch(() => {});
                focusGame();
                break;
            case "load":
                closeSheet(true);
                load(pressed.dataset.entry);
                break;
            case "menu": openSheet(); break;
            case "keys": changeControls(false); break;
            case "continue": closeSheet(true); break;
            case "size": openSize(); break;
            case "all": showAll(true); break;
            case "sheet-back": showAll(false); break;
            case "restart": restart(); break;
            case "end":
                // the way back of the head: it keeps everything first
                closeSheet(false);
                one(".play-head a").click();
                break;
            case "restore": {
                if (started) frame.pause();
                // the memory of now is sent first, so it stays in the list too
                await new Promise(resolve => setTimeout(resolve, 500));
                await keeper.idle();
                if (keeper.stopped) break;
                if (await json("POST", `/saves/entries/${pressed.dataset.entry}/current`)) {
                    keeper.stop();
                    leaving = true;
                    location.reload();
                } else toast("load-failed");
                break;
            }
        }
    });

    // rename and delete are the forms of the kit's menu; they never leave the page
    root.addEventListener("submit", async event => {
        event.preventDefault();
        const form = event.target;
        const kind = form.querySelector('input[name="act"]')?.value;
        const owner = form.closest("[data-entry]");
        if (!owner) return;
        const entry = owner.dataset.entry;
        form.closest("details")?.removeAttribute("open");
        if (kind === "rename") {
            let input;
            if (await ask("rename", dialog => { input = dialog.querySelector("input"); input.value = owner.dataset.saveName; }) !== "ok") return;
            const answer = await call("PUT", `/saves/entries/${entry}/name`, new TextEncoder().encode(input.value));
            if (!answer?.ok) return toast("save-failed");
        } else if (kind === "delete") {
            if (await ask("delete") !== "ok") return;
            const answer = await call("DELETE", `/saves/entries/${entry}`);
            if (!answer?.ok) return toast("save-failed");
        } else return;
        refreshSaves();
    });

    // A link of the page or of the menu: the game is kept first, then the same link is clicked again and does what it does. It listens before the link's own
    // handlers, because a way back goes back in the history.
    document.addEventListener("click", event => {
        const link = event.target.closest?.("a[href]");
        if (!link || event.defaultPrevented || event.button !== 0 || event.ctrlKey || event.metaKey || event.shiftKey || event.altKey || link.target || link.hasAttribute("download")) return;
        const target = new URL(link.href, location.href);
        if (target.origin !== location.origin || link.getAttribute("href").startsWith("#") || !started || leaving) return;
        event.preventDefault();
        Promise.race([leave(), new Promise(resolve => setTimeout(resolve, 8000))]).finally(() => { link.click(); });
    }, true);

    one("[data-volume]").addEventListener("input", event => frame.setVolume(event.target.value / 100));
    one("[data-volume]").addEventListener("change", focusGame);
    stage.addEventListener("click", focusGame);
    // into full screen and out of it again, the keys stay with the game
    document.addEventListener("fullscreenchange", () => { if (started) focusGame(); });

    document.addEventListener("visibilitychange", () => {
        if (leaving || !started) return show();
        if (document.visibilityState === "visible") {
            show();
            // a phone has no button to go on with but the sheet's
            if (coarse && paused) openSheet();
            return;
        }
        report(1);
        // a phone may throw a hidden page away, so a paused game is kept too
        const keep = (coarse || !paused) && shouldKeepAutomaticState(clock.playedMs, keeper.stopped);
        show();
        (keep ? keepState(true) : Promise.resolve()).finally(() => coarse ? openSheet() : frame.pause());
    });
    window.addEventListener("pagehide", () => report(1));
    // back from the browser's page cache the frame has ended: load again
    window.addEventListener("pageshow", event => { if (event.persisted) location.reload(); });

    const pad = one("[data-pad]");
    const none = one("span", pad).textContent;

    function showPad() {
        const found = connectedPad();
        pad.classList.toggle("on", !!found);
        const name = found && padName(found);
        one("span", pad).textContent = found ? pad.dataset.connected.replace("{name}", name || "Gamepad") : none;
    }

    showPad();
    window.addEventListener("gamepadconnected", showPad);
    window.addEventListener("gamepaddisconnected", showPad);
    setInterval(() => {
        showPad();
        report(60);
        if (keeper.unsent) keeper.retry().then(memoryResult);
    }, 10_000);

    show();
    boot().catch(failed);
}
