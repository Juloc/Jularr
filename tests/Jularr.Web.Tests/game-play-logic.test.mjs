// Run with: node --test tests/Jularr.Web.Tests/*.test.mjs
import test from "node:test";
import assert from "node:assert/strict";

import { createMemoryKeeper, createPlayClock, keptKey, shouldKeepAutomaticState } from "../../src/Jularr.Web/Assets/game-play-logic.js";

const bytes = (...values) => new Uint8Array(values);

/** A server with one save memory, and the browser's store. */
function world() {
    const server = { revision: 0, data: null, down: false, writes: [] };
    const kept = new Map();
    const store = {
        get: async key => kept.get(key) ?? null,
        put: async (key, value) => { kept.set(key, value); },
        remove: async key => { kept.delete(key); }
    };
    const send = async (data, basedOn) => {
        if (server.down) return null;
        server.writes.push([...data]);
        if (server.data && basedOn !== server.revision) return { isCurrent: false, revision: server.revision, entryId: 7 };
        server.data = data;
        server.revision++;
        return { isCurrent: true, revision: server.revision, entryId: 1 };
    };
    const keeper = (person = "anna", asset = "1") => createMemoryKeeper({ person, asset, store, send });
    return { server, kept, keeper };
}

test("writes only a memory that changed, each time based on the revision it got", async () => {
    const { server, kept, keeper } = world();
    const memory = keeper();
    memory.loaded(bytes(1), 0);
    assert.equal((await memory.write(bytes(1))).state, "skipped");
    assert.equal((await memory.write(bytes(2))).state, "saved");
    assert.equal((await memory.write(bytes(2))).state, "skipped");
    assert.equal((await memory.write(bytes(3))).state, "saved");
    assert.deepEqual(server.writes, [[2], [3]]);
    assert.equal(kept.size, 0);
});

test("stops writing when another device went on, until the person takes the save from here", async () => {
    const { server, keeper } = world();
    const here = keeper();
    here.loaded(null, 0);
    await here.write(bytes(1));
    server.data = bytes(9);
    server.revision = 5;

    const answer = await here.write(bytes(2));
    assert.deepEqual(answer, { state: "conflict", entryId: 7 });
    assert.equal(here.stopped, true);
    assert.equal((await here.write(bytes(3))).state, "skipped");

    here.goOn(5);
    assert.equal((await here.write(bytes(3))).state, "saved");
    assert.deepEqual([...server.data], [3]);
});

test("keeps a save the server did not take and sends it next time, based on the old revision, before the game starts", async () => {
    const { server, kept, keeper } = world();
    const first = keeper();
    first.loaded(null, 0);
    await first.write(bytes(1));
    server.down = true;
    assert.equal((await first.write(bytes(2))).state, "unsent");
    assert.equal(first.unsent, true);
    assert.equal(kept.get(keptKey("anna", "1")).basedOn, 1);

    const still = await keeper().sendKept();
    assert.equal(still.state, "unsent");
    assert.deepEqual([...still.data], [2]);

    server.down = false;
    assert.equal((await keeper().sendKept()).state, "sent");
    assert.deepEqual([...server.data], [2]);
    assert.equal(kept.size, 0);
    assert.equal((await keeper().sendKept()).state, "none");
});

test("a kept save that meets a newer one is left to the person, and the server keeps both", async () => {
    const { server, kept, keeper } = world();
    server.down = true;
    const first = keeper();
    first.loaded(bytes(1), 1);
    await first.write(bytes(2));
    server.down = false;
    server.data = bytes(9);
    server.revision = 4;

    const later = keeper();
    assert.deepEqual(await later.sendKept(), { state: "conflict", entryId: 7 });
    assert.equal(later.stopped, false);
    assert.deepEqual([...server.data], [9]);
    assert.equal(kept.size, 0);
});

test("a kept save belongs to one person and one game only", async () => {
    const { server, kept, keeper } = world();
    server.down = true;
    const anna = keeper("anna", "1");
    await anna.write(bytes(2));
    server.down = false;

    assert.equal((await keeper("ben", "1").sendKept()).state, "none");
    assert.equal((await keeper("anna", "2").sendKept()).state, "none");
    assert.equal(server.writes.length, 0);
    assert.equal(kept.size, 1);

    // a record that names somebody else is not sent, even under this person's key
    kept.set(keptKey("ben", "1"), kept.get(keptKey("anna", "1")));
    assert.equal((await keeper("ben", "1").sendKept()).state, "none");
    assert.equal(server.writes.length, 0);
});

test("writes nothing after it was stopped", async () => {
    const { server, keeper } = world();
    const stopped = keeper();
    stopped.stop();
    assert.equal((await stopped.write(bytes(2))).state, "skipped");
    assert.equal(server.writes.length, 0);
});

test("an automatic state is kept after more than a minute of play, not after a conflict", () => {
    assert.equal(shouldKeepAutomaticState(60_000, false), false);
    assert.equal(shouldKeepAutomaticState(60_001, false), true);
    assert.equal(shouldKeepAutomaticState(600_000, true), false);
});

test("play time counts only while it runs, in reports of at most five minutes, and sleeping is not play", () => {
    let now = 0;
    const clock = createPlayClock(() => now);
    now = 10_000;
    assert.equal(clock.take(), 0);
    clock.set(true);
    for (let tick = 0; tick < 40; tick++) {
        now += 10_000;
        clock.set(true);
    }
    assert.equal(clock.take(), 300);
    assert.equal(clock.take(), 100);
    clock.set(false);
    now += 500_000;
    assert.equal(clock.take(), 0);
    clock.set(true);
    now += 3_600_000;
    assert.equal(clock.take(), 30);
    assert.equal(clock.playedMs, 430_000);
});
