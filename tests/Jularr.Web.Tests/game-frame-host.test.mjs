// The checks of what the emulator frame sends back (src/Jularr.Web/Assets/game-frame-host.js): run with `node --test tests/Jularr.Web.Tests/*.test.mjs`.
import assert from "node:assert/strict";
import { test } from "node:test";
import { fetchEmulatorFile, isEmulatorFile, readFrameMessage } from "../../src/Jularr.Web/Assets/game-frame-host.js";

const frame = {};
const from = (data, source = frame, origin = "null") => readFrameMessage({ source, origin, data }, frame);
const size = count => new ArrayBuffer(count);
const max = 16 * 1024 * 1024;

test("only the own frame without an origin is heard", () => {
    assert.deepEqual(from({ kind: "ready" }), { kind: "ready" });
    assert.equal(from({ kind: "ready" }, {}), null);
    assert.equal(from({ kind: "ready" }, frame, "https://example.com"), null);
    assert.equal(readFrameMessage({ source: null, origin: "null", data: { kind: "ready" } }, null), null);
});

test("unknown kinds and wrong types are dropped", () => {
    for (const data of [null, "ready", {}, { kind: "start" }, { kind: "memory", data: "abc" }, { kind: "memory", data: new Uint8Array(4) }, { kind: "memory", data: size(0) },
        { kind: "state" }, { kind: "paused", paused: "yes" }, { kind: "error", code: "<b>" }, { kind: "input", by: "mouse" }]) {
        assert.equal(from(data), null, JSON.stringify(data));
    }
});

test("data and picture are limited in size", () => {
    assert.equal(from({ kind: "memory", data: size(max) }).data.byteLength, max);
    assert.equal(from({ kind: "memory", data: size(max + 1) }), null);
    assert.equal(from({ kind: "state", data: size(2 * max) }).data.byteLength, 2 * max);
    assert.equal(from({ kind: "state", data: size(2 * max + 1) }), null);
    assert.equal(from({ kind: "state", data: size(8), picture: size(512 * 1024 + 1) }).picture, null);
    assert.equal(from({ kind: "state", data: size(8), picture: size(512 * 1024) }).picture.byteLength, 512 * 1024);
});

test("only the checked fields are passed on", () => {
    assert.deepEqual(from({ kind: "paused", paused: true, extra: 1 }), { kind: "paused", paused: true, ended: false });
});

test("the frame is given files below the emulator's data folder only", () => {
    const core = "/emulator/data/cores/mgba-legacy-wasm.data";
    assert.equal(isEmulatorFile(core), true);
    assert.deepEqual(from({ kind: "file", id: 1, path: core }), { kind: "file", id: 1, path: core });
    for (const path of ["/emulator/data/../version.json", "/emulator/data/a/../../x", "//example.com/emulator/data/x", "/emulator/data//x", "/emulator/data/x?y=1", "/emulator/data/x#y",
        "/emulator/data/%2e%2e/x", "/emulator/x.js", "/play/1/memory", "https://example.com/emulator/data/x", "/emulator/data/", "cores/x", 5, undefined]) {
        assert.equal(isEmulatorFile(path), false, String(path));
        assert.equal(from({ kind: "file", id: 1, path }), null, String(path));
    }
    assert.equal(from({ kind: "file", id: "1", path: core }), null);
    assert.equal(from({ kind: "file", id: 1, path: core }, {}), null);
});

test("a file that is refused, missing or too large is left to the frame", async () => {
    const answer = (count, ok = true) => async () => ({ ok, headers: new Headers({ "content-length": String(count) }), arrayBuffer: async () => size(count) });
    assert.equal((await fetchEmulatorFile("/emulator/data/loader.js", answer(8))).byteLength, 8);
    assert.equal(await fetchEmulatorFile("/emulator/data/loader.js", answer(8, false)), null);
    assert.equal(await fetchEmulatorFile("/emulator/data/loader.js", answer(32 * 1024 * 1024 + 1)), null);
    assert.equal(await fetchEmulatorFile("/emulator/data/loader.js", async () => { throw new Error("offline"); }), null);
    assert.equal(await fetchEmulatorFile("/play/1/memory", answer(8)), null);
});
