import { test } from 'node:test';
import assert from 'node:assert/strict';
import * as logic from '../../src/Jularr.Web/Assets/listen-logic.js';

const parts = [{ number: 1, offsetMs: 0, durationMs: 100000 }, { number: 2, offsetMs: 100000, durationMs: 100000 }];
const chapters = [{ number: 1, startMs: 0, durationMs: 60000 }, { number: 2, startMs: 60000, durationMs: 40000 }, { number: 3, startMs: 100000 }];

test('a place over the parts', () => {
    assert.deepEqual(logic.partAt(parts, 0), { number: 1, positionMs: 0 });
    assert.deepEqual(logic.partAt(parts, 100000), { number: 2, positionMs: 0 });
    assert.deepEqual(logic.partAt(parts, 150000), { number: 2, positionMs: 50000 });
    assert.equal(logic.wholeAt(parts, 2, 50000), 150000);
    assert.equal(logic.nextPart(parts, 1).number, 2);
    assert.equal(logic.nextPart(parts, 2), null);
    assert.equal(logic.clampPlace(999999, 200000), 199500);
    assert.equal(logic.clampPlace(-5, 200000), 0);
});

test('the chapter at a place and the steps between chapters', () => {
    assert.equal(logic.chapterAt(chapters, 0), 0);
    assert.equal(logic.chapterAt(chapters, 60000), 1);
    assert.equal(logic.chapterAt(chapters, 199999), 2);
    assert.equal(logic.chapterAt([], 5), -1);
    assert.equal(logic.chapterEnd(chapters, 2, 200000), 200000);
    assert.equal(logic.chapterEnd(chapters, 0, 200000), 60000);
    assert.equal(logic.chapterTarget(chapters, 70000, -1), 60000);
    assert.equal(logic.chapterTarget(chapters, 61000, -1), 0);
    assert.equal(logic.chapterTarget(chapters, 1000, -1), 0);
    assert.equal(logic.chapterTarget(chapters, 1000, 1), 60000);
    assert.equal(logic.chapterTarget(chapters, 150000, 1), null);
});

test('the sleep timer by minutes and to the end of the chapter, with the fade', () => {
    const minutes = logic.sleepOf('10', 1000, chapters, 0, 200000);
    assert.equal(logic.sleepLeft(minutes, 1000, 0, 1), 600);
    assert.equal(logic.sleepLeft(minutes, 1000 + 700000, 0, 1), 0);
    const chapter = logic.sleepOf('chapter', 0, chapters, 70000, 200000);
    assert.equal(chapter.endPlaceMs, 100000);
    assert.equal(logic.sleepLeft(chapter, 0, 70000, 2), 15);
    assert.equal(logic.sleepOf('off', 0, chapters, 0, 200000), null);
    assert.equal(logic.sleepLeft(null, 0, 0, 1), Infinity);
    assert.equal(logic.fade(60), 1);
    assert.equal(logic.fade(5), 0.5);
    assert.equal(logic.fade(0), 0);
});

test('the queue and what differs between the kinds', () => {
    const queue = logic.queueOf([{ kind: 'audiobook' }, { kind: 'music' }], 7);
    assert.equal(logic.current(queue).kind, 'music');
    assert.equal(logic.current(logic.queueOf([])), null);
    assert.equal(logic.kindOf({ kind: 'audiobook' }).back, 15);
    assert.equal(logic.kindOf({ kind: 'audiobook' }).forward, 30);
    assert.equal(logic.kindOf({ kind: 'music' }).sleep, false);
    assert.equal(logic.kindOf({ kind: 'music' }).shuffle, true);
});

test('times', () => {
    assert.equal(logic.clock(1042900), '17:22');
    assert.equal(logic.clock(3723000), '1:02:03');
    assert.deepEqual(logic.hoursMinutes(34000000), { h: 9, m: 26 });
    assert.deepEqual(logic.hoursMinutes(1000), { h: 0, m: 1 });
});

test('the place to start at: the young note of this tab, else the server', () => {
    const note = { id: '7', place: 50000, time: 1000000 };
    assert.equal(logic.resumePlace(note, '7', 20000, 1030000, 200000), 50000);
    assert.equal(logic.resumePlace(note, '7', 20000, 1060000, 200000), 20000);
    assert.equal(logic.resumePlace(note, '8', 20000, 1030000, 200000), 20000);
    assert.equal(logic.resumePlace(null, '7', 20000, 1030000, 200000), 20000);
    assert.equal(logic.resumePlace({ ...note, place: 199500 }, '7', 0, 1030000, 200000), 0);
});

const songs = [1, 2, 3].map(itemId => ({ itemId }));
const { REPEAT } = logic;

test('the end of the queue follows the repeat rule', () => {
    assert.equal(logic.nextIndex(songs, 0, REPEAT.none, false), 1);
    assert.equal(logic.nextIndex(songs, 2, REPEAT.none, false), null);
    assert.equal(logic.nextIndex(songs, 2, REPEAT.all, false), 0);
    assert.equal(logic.nextIndex(songs, 1, REPEAT.one, false), 1);
    assert.equal(logic.nextIndex(songs, 1, REPEAT.one, true), 2);
    assert.equal(logic.nextIndex(songs, 2, REPEAT.one, true), 0);
});

test('songs that cannot play are passed over and the queue still ends', () => {
    assert.equal(logic.nextIndex(songs, 0, REPEAT.all, true, new Set([2])), 2);
    assert.equal(logic.nextIndex(songs, 0, REPEAT.all, true, new Set([1, 2, 3])), null);
    assert.equal(logic.nextIndex(songs, 1, REPEAT.one, false, new Set([2])), 2);
});

test('previous goes to the start of the song after three seconds', () => {
    assert.equal(logic.previousIndex(songs, 1, REPEAT.none, 4000), 1);
    assert.equal(logic.previousIndex(songs, 1, REPEAT.none, 1000), 0);
    assert.equal(logic.previousIndex(songs, 0, REPEAT.none, 1000), 0);
    assert.equal(logic.previousIndex(songs, 0, REPEAT.all, 1000), 2);
});

test('a song takes its pictures from this host only', () => {
    assert.equal(logic.pictureOf('https://example.com/a.jpg', 500), '/api/v1/covers/external?u=https%3A%2F%2Fexample.com%2Fa.jpg&w=500');
    assert.equal(logic.pictureOf('/api/v1/covers/work/1?v=2', 500), '/api/v1/covers/work/1?v=2&w=500');
    assert.equal(logic.pictureOf(null, 500), '');
});
