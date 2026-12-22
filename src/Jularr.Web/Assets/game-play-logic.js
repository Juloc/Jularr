// What the play page decides, apart from the page itself (docs/plans/games.md, P4): when the save memory is written, what happens when another device went on, the save this browser keeps until
// the server has it, and the play time. Nothing here touches the page or the network; both come in from outside (tests/Jularr.Web.Tests/game-play-logic.test.mjs).

export const maxStateBytes = 16 * 1024 * 1024;
export const maxPictureBytes = 512 * 1024;

export const same = (left, right) => !!left && !!right && left.length === right.length && left.every((value, index) => value === right[index]);

export const isGzip = bytes => bytes.length > 2 && bytes[0] === 0x1f && bytes[1] === 0x8b;

/** The key under which a save the server does not have yet is kept: it belongs to one person and one game. */
export const keptKey = (person, asset) => `${person}:${asset}`;

/**
 * The save memory of one game for one person.
 * store: get(key), put(key, value), remove(key) of this browser. send(data, basedOn): the server's answer { isCurrent, revision, entryId }, or null when it did not take it.
 */
export function createMemoryKeeper({ person, asset, store, send }) {
    const key = keptKey(person, asset);
    let revision = 0;
    let known = null;
    let pending = null;
    let stopped = false;
    let queue = Promise.resolve();

    const own = record => record && record.person === person && record.asset === asset && record.data?.length ? record : null;
    const answered = async (data, answer) => {
        await store.remove(key);
        pending = null;
        if (!answer.isCurrent) {
            stopped = true;
            return { state: "conflict", entryId: answer.entryId };
        }
        revision = answer.revision;
        known = data;
        return { state: "saved" };
    };

    // kept first, sent second: a page that dies in between still has it
    async function deliver(data) {
        await store.put(key, { person, asset, data, basedOn: revision });
        const answer = await send(data, revision);
        if (!answer) {
            pending = data;
            return { state: "unsent" };
        }
        return answered(data, answer);
    }

    const line = step => {
        const result = queue.then(step);
        queue = result.catch(() => {});
        return result;
    };

    return {
        get stopped() { return stopped; },
        get unsent() { return pending !== null; },
        /** What the server has, as the game starts with it: revision 0 and no data when there is none. */
        loaded(data, atRevision) {
            revision = atRevision;
            known = data;
        },
        /**
         * Sends a save kept by an earlier visit, before the game starts. "none": nothing was kept. "sent": the server has it. "conflict": another device went on, the kept one is in the list.
         * "unsent": the server did not take it; the game starts with it (data).
         */
        sendKept() {
            return line(async () => {
                const record = own(await store.get(key));
                if (!record) return { state: "none" };
                revision = record.basedOn;
                const answer = await send(record.data, record.basedOn);
                if (!answer) {
                    pending = record.data;
                    return { state: "unsent", data: record.data };
                }
                const result = await answered(record.data, answer);
                stopped = false;
                return result.state === "saved" ? { state: "sent" } : result;
            });
        },
        /** The game's memory changed. "skipped": nothing to do. */
        write(data) {
            return line(async () => {
                if (stopped || same(known, data) && pending === null) return { state: "skipped" };
                return deliver(data);
            });
        },
        /** Tries a save the server did not take once more. */
        retry() {
            return line(async () => stopped || pending === null ? { state: "skipped" } : deliver(pending));
        },
        /** The person goes on with the save from here: it is the server's current one now, at this revision. */
        goOn(atRevision) {
            revision = atRevision;
            stopped = false;
        },
        /** Writes nothing more. */
        stop() { stopped = true; },
        /** Waits for the writes under way. */
        idle: () => queue
    };
}

/** An automatic state is stored on leaving only after more than a minute of play, and never after another device went on. */
export const shouldKeepAutomaticState = (playedMs, stopped) => playedMs > 60_000 && !stopped;

/** Play time counts only while the game runs in a visible page; it is reported in pieces of 1 to 300 seconds. now() is a clock in milliseconds. */
export function createPlayClock(now) {
    let since = null;
    let unreported = 0;
    let total = 0;

    function count() {
        if (since === null) return;
        const moment = now();
        // a gap far longer than the page's own ticks is a sleeping device, not play
        const passed = Math.min(Math.max(0, moment - since), 30_000);
        unreported += passed;
        total += passed;
        since = moment;
    }

    return {
        /** Also the page's tick: call it at least every half minute while it counts. */
        set(counting) {
            count();
            since = counting ? now() : null;
        },
        get playedMs() {
            count();
            return total;
        },
        /** The seconds to report now (at most 300), or 0 while there are fewer than `least`. */
        take(least = 1) {
            count();
            const seconds = Math.min(300, Math.floor(unreported / 1000));
            if (seconds < Math.max(1, least)) return 0;
            unreported -= seconds * 1000;
            return seconds;
        }
    };
}
