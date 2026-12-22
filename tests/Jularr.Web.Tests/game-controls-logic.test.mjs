// Run with: node --test tests/Jularr.Web.Tests/*.test.mjs
import test from "node:test";
import assert from "node:assert/strict";
import { readFileSync } from "node:fs";

import {
    assign, defaults, difference, effective, gamepadLabel, heldInputs, keyLabel, keyNames, padKind, padName, parseEntries, refusedKey, rowsOf
} from "../../src/Jularr.Web/Assets/game-controls-logic.js";

const emulator = readFileSync(new URL("../../src/Jularr.Frontend/wwwroot/emulator/data/src/emulator.js", import.meta.url), "utf8");

test("the defaults and the key names are the emulator's own", () => {
    const controls = emulator.slice(emulator.indexOf("this.defaultControllers = {"), emulator.indexOf("this.keyMap = {"));
    const first = controls.slice(0, controls.indexOf("1: {},"));
    for (const [button, key] of Object.entries(defaults.keyboard)) {
        const found = new RegExp(`\\b${button}: \\{\\s*"value": "([^"]*)",?\\s*"value2": "([^"]*)"`).exec(first);
        assert.ok(found, `button ${button}`);
        assert.equal(key, found[1], `key of ${button}`);
        assert.equal(defaults.gamepad[button], found[2], `gamepad of ${button}`);
    }

    const map = emulator.slice(emulator.indexOf("this.keyMap = {"), emulator.indexOf("setupKeys() {"));
    const theirs = Object.fromEntries([...map.matchAll(/(\d+): "([^"]*)"/g)].map(found => [found[1], found[2]]).filter(([code]) => code !== "0"));
    assert.deepEqual(keyNames, theirs);
});

test("a system has rows for exactly its buttons, directions first", () => {
    assert.deepEqual(rowsOf("mgba").map(row => row.button), [4, 5, 6, 7, 8, 0, 10, 11, 2, 3]);
    assert.deepEqual(rowsOf("mgba").map(row => row.direction ?? row.label), ["up", "down", "left", "right", "A", "B", "L", "R", "Select", "Start"]);
    assert.deepEqual(rowsOf("mupen64plus_next").map(row => row.button), [19, 18, 17, 16, 0, 1, 10, 12, 11, 3]);
});

test("a key that is already used changes places with the old one", () => {
    const map = { 8: "z", 0: "x", 3: "enter" };
    assert.deepEqual(assign(map, 8, "x"), { 8: "x", 0: "z", 3: "enter" });
    assert.deepEqual(assign(map, 8, "p"), { 8: "p", 0: "x", 3: "enter" });
    assert.deepEqual(assign(map, 8, "z"), map);
    assert.deepEqual(map, { 8: "z", 0: "x", 3: "enter" });
});

test("only what differs from the default is stored, and it comes back over the default", () => {
    const fresh = effective("keyboard", "mgba", []);
    assert.equal(fresh[8], "z");
    assert.equal(Object.keys(fresh).length, 10);
    assert.deepEqual(difference("keyboard", fresh), []);

    const changed = assign(fresh, 8, "x");
    assert.deepEqual(difference("keyboard", changed), ["0=z", "8=x"]);
    assert.deepEqual(effective("keyboard", "mgba", difference("keyboard", changed)), changed);
    assert.deepEqual(difference("gamepad", assign(effective("gamepad", "mgba", []), 8, "BUTTON_2")), ["0=BUTTON_1", "8=BUTTON_2"]);
});

test("stored entries for other buttons or with unknown values are ignored", () => {
    assert.deepEqual(parseEntries("keyboard", ["8=p", "99=p", "0=nonsense", "junk", "=a", "3=escape"]), { 8: "p" });
    assert.equal(effective("keyboard", "gambatte", ["10=p"])[10], undefined);
});

test("keys the page or the browser needs are refused", () => {
    for (const code of [27, 9, 91, 92, 93, 224, ...Array.from({ length: 12 }, (_, i) => 112 + i)]) assert.equal(refusedKey({ keyCode: code }), true, `key ${code}`);
    assert.equal(refusedKey({ keyCode: 65, metaKey: true }), true);
    assert.equal(refusedKey({ keyCode: 226 }), true);
    for (const code of [65, 13, 32, 37, 16, 17]) assert.equal(refusedKey({ keyCode: code }), false, `key ${code}`);
});

test("keys read as they are printed", () => {
    const words = { space: "Leertaste", ctrl: "Strg" };
    assert.equal(keyLabel("up arrow", words), "↑");
    assert.equal(keyLabel("z", words), "Z");
    assert.equal(keyLabel("enter", words), "Enter");
    assert.equal(keyLabel("space", words), "Leertaste");
    assert.equal(keyLabel("ctrl", words), "Strg");
    assert.equal(keyLabel("numpad 4", words), "Num 4");
    assert.equal(keyLabel("semi-colon", words), ";");
});

test("gamepad inputs read as people know them", () => {
    const words = { padUp: "Steuerkreuz ↑", padDown: "Steuerkreuz ↓", padLeft: "Steuerkreuz ←", padRight: "Steuerkreuz →", view: "Ansicht", menu: "Menü", button: "Taste {n}", leftStick: "Linker Stick", rightStick: "Rechter Stick" };
    const xbox = input => gamepadLabel(input, "xbox", words);
    assert.deepEqual(["BUTTON_1", "BUTTON_2", "LEFT_TOP_SHOULDER", "RIGHT_TOP_SHOULDER", "SELECT", "START", "DPAD_UP", "LEFT_STICK_Y:-1"].map(xbox),
        ["A", "B", "LB", "RB", "Ansicht", "Menü", "Steuerkreuz ↑", "Linker Stick ↑"]);
    assert.deepEqual(["BUTTON_1", "BUTTON_2", "BUTTON_3", "BUTTON_4", "LEFT_TOP_SHOULDER", "SELECT", "START"].map(input => gamepadLabel(input, "playstation", words)),
        ["✕", "○", "□", "△", "L1", "Share", "Options"]);
    assert.equal(xbox("GAMEPAD_16"), "Taste 17");
    assert.equal(gamepadLabel("BUTTON_1", "plain", words), "Taste 1");
    assert.equal(gamepadLabel("DPAD_UP", "plain", words), "Taste 13");
});

test("a gamepad's kind and name", () => {
    assert.equal(padKind({ id: "Xbox 360 Controller (XInput STANDARD GAMEPAD)", mapping: "standard" }), "xbox");
    assert.equal(padKind({ id: "Wireless Controller (STANDARD GAMEPAD Vendor: 054c Product: 09cc)", mapping: "standard" }), "playstation");
    assert.equal(padKind({ id: "USB Gamepad", mapping: "" }), "plain");
    assert.equal(padName({ id: "Wireless Controller (STANDARD GAMEPAD Vendor: 054c Product: 09cc)" }), "Wireless Controller");
});

test("what a gamepad holds, as the emulator names it", () => {
    const pad = { buttons: [{ pressed: false }, { pressed: true }, ...Array.from({ length: 15 }, (_, i) => ({ pressed: i === 14 }))], axes: [0.9, -0.2, 0, -0.8] };
    assert.deepEqual(heldInputs(pad), ["BUTTON_2", "GAMEPAD_16", "LEFT_STICK_X:+1", "RIGHT_STICK_Y:-1"]);
});
