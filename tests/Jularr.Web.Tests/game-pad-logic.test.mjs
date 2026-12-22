// Run with: node --test tests/Jularr.Web.Tests/*.test.mjs
import test from "node:test";
import assert from "node:assert/strict";

import { buttonsAt, createPadState, padOf, sizeKey, sizeOf } from "../../src/Jularr.Web/Assets/game-pad-logic.js";

const all = pad => [...pad.shoulders.left, ...pad.face, ...pad.shoulders.right, ...pad.menu].map(key => key.label).join(" ");

test("each system has its own buttons", () => {
    assert.equal(all(padOf("mgba")), "L A B R Select Start");
    assert.equal(all(padOf("gambatte")), "A B Select Start");
    assert.equal(all(padOf("melonds")), "L A B X Y R Select Start");
    assert.equal(all(padOf("segaMD")), "A B C Start");
    assert.deepEqual(padOf("mgba").cross, [4, 5, 6, 7]);
    assert.deepEqual(padOf("mupen64plus_next").cross, [19, 18, 17, 16]);
    assert.equal(all(padOf("toString")), "A B Select Start");
});

const regions = {
    keys: [{ button: 8, x: 300, y: 100, width: 74, height: 74 }, { button: 0, x: 220, y: 150, width: 74, height: 74 }, { button: 2, x: 100, y: 400, width: 60, height: 34 }],
    cross: { x: 90, y: 190, radius: 78, buttons: [4, 5, 6, 7] }
};
const at = (x, y) => buttonsAt(regions, x, y);

test("a point means the button under it, the cross also two sides at once", () => {
    assert.deepEqual(at(337, 137), [8]);
    assert.deepEqual(at(257, 187), [0]);
    assert.deepEqual(at(90, 130), [4]);
    assert.deepEqual(at(90, 250), [5]);
    assert.deepEqual(at(30, 190), [6]);
    assert.deepEqual(at(150, 190), [7]);
    assert.deepEqual(at(135, 145), [4, 7]);
    assert.deepEqual(at(45, 235), [5, 6]);
    assert.deepEqual(at(92, 192), []);
    assert.deepEqual(at(200, 300), []);
});

test("a small button counts over 44 px", () => {
    assert.deepEqual(at(130, 396), [2]);
    assert.deepEqual(at(130, 394), []);
});

test("two fingers hold together, sliding changes what is pressed, and everything can be let go", () => {
    const sent = [];
    const state = createPadState((button, down) => sent.push((down ? "+" : "-") + button));
    state.press(1, [7]);
    state.press(2, [8]);
    state.press(2, [0]);
    assert.deepEqual(sent, ["+7", "+8", "-8", "+0"]);

    sent.length = 0;
    state.press(3, [0]);
    state.lift(2);
    assert.deepEqual(sent, [], "another finger still holds it");

    state.releaseAll();
    assert.deepEqual(sent.sort(), ["-0", "-7"]);
    assert.equal(state.has(1), false);
    sent.length = 0;
    state.lift(1);
    assert.deepEqual(sent, []);
});

test("the size of the buttons belongs to one person and is the middle one until chosen", () => {
    assert.deepEqual(["small", "large", "huge", null, undefined].map(sizeOf), ["small", "large", "medium", "medium", "medium"]);
    assert.notEqual(sizeKey("a"), sizeKey("b"));
});
