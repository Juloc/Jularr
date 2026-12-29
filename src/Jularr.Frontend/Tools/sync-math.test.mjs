import assert from 'node:assert/strict';
import { readFileSync } from 'node:fs';
import { runInNewContext } from 'node:vm';
import { test } from 'node:test';
import ts from './transpile.mjs';

const source = readFileSync(new URL('../Modules/Player/SyncMath.ts', import.meta.url), 'utf8');
const exports = {};
runInNewContext(ts.transpileModule(source, { compilerOptions: { module: ts.ModuleKind.CommonJS } }).outputText, { exports });
const plain = value => JSON.parse(JSON.stringify(value));

test('The person\'s languages and what runs stand first, the rest by name', () => {
    const line = (language, label, chosen = false) => ({ language, label, chosen });
    const { near, more } = exports.splitLanguages([line('ta', 'Tamil'), line('fr', 'French'), line('en', 'English'), line('ja', 'Japanese', true), line('de', 'German')], ['de', 'en']);
    assert.deepEqual(plain(near.map(entry => entry.label)), ['German', 'English', 'Japanese']);
    assert.deepEqual(plain(more.map(entry => entry.label)), ['French', 'Tamil']);
});

const look = {};
runInNewContext(ts.transpileModule(readFileSync(new URL('../Modules/Player/SubtitleLook.ts', import.meta.url), 'utf8'), { compilerOptions: { module: ts.ModuleKind.CommonJS } }).outputText, { exports: look, require: () => ({}) });

test('The look of the subtitles: the ends stay, Reset leaves the second one, a spoiled value is the usual one', () => {
    assert.equal(look.stepLook(look.Usual, 'color', -1).color, 'white');
    assert.equal(look.stepLook(look.Usual, 'color', 1).color, 'yellow');
    const changed = { ...look.Usual, size: 150, secondColor: 'blue' };
    assert.equal(look.resetLook(changed).size, 100);
    assert.equal(look.resetLook(changed).secondColor, 'blue');
    assert.equal(look.readLook('{"size":900,"font":"x","bold":true}').size, 200);
    assert.equal(look.readLook('{"size":900,"font":"x","bold":true}').font, 'plain');
    assert.deepEqual(plain(look.readLook('nonsense')), plain(look.Usual));
    assert.equal(look.lookStyle(look.Usual)['--sub-size'], '1');
});

test('Sound and subtitles against the picture, with the numbers of the TV app\'s tests', () => {
    const { twoPoint, startsNow, stepTempo, moved, offsetText, typedOffset, videoTime, trackTime, Tempos } = exports;
    const offsetAt = (v, truth, tempo = 1) => ({ videoMs: v, timing: { offsetMs: Math.round(v - (v - truth.offsetMs) * truth.tempo / tempo), tempo } });
    for (const [truth, from, to, used] of [[{ offsetMs: 500, tempo: 0.95904 }, 60_000, 180_000, 1], [{ offsetMs: -800, tempo: 1.04 }, 100_000, 400_000, 1.04271]]) {
        const found = twoPoint(offsetAt(from, truth, used), offsetAt(to, truth, used), 10_000);
        assert.ok(Math.abs(found.tempo - truth.tempo) < 0.00002 && Math.abs(found.offsetMs - truth.offsetMs) <= 3);
    }
    assert.equal(twoPoint({ videoMs: 60_000, timing: { offsetMs: 0, tempo: 1 } }, { videoMs: 660_000, timing: { offsetMs: 600, tempo: 1 } }, 10_000).tempo, 0.999);
    assert.equal(twoPoint({ videoMs: 0, timing: { offsetMs: 0, tempo: 1 } }, { videoMs: 59_999, timing: { offsetMs: 10, tempo: 1 } }, 10_000), 'tooClose');
    assert.equal(twoPoint({ videoMs: 60_000, timing: { offsetMs: 0, tempo: 1 } }, { videoMs: 120_000, timing: { offsetMs: 9_000, tempo: 1 } }, 10_000), 'doesNotFit');
    assert.deepEqual([stepTempo(1, 1), stepTempo(0.959, 1), stepTempo(Tempos[1], -1), stepTempo(0.9, -1)], [1.001, 0.96, 0.959, 0.9]);
    assert.equal(moved({ offsetMs: 9_995, tempo: 1 }, 10, 10_000).offsetMs, 10_000);
    assert.equal(videoTime(105_000, { offsetMs: 500, tempo: 1 }), 105_500);
    assert.equal(videoTime(96_000, { offsetMs: 0, tempo: 0.96 }), 100_000);
    assert.equal(trackTime(100_000, { offsetMs: -2_000, tempo: 1 }), 102_000);
    assert.equal(startsNow(105_000, 106_200, { offsetMs: 0, tempo: 1 }).offsetMs, 1_200);
    assert.deepEqual(plain(startsNow(96_000, 101_680, { offsetMs: 4_000, tempo: 0.96 })), { offsetMs: 1_680, tempo: 0.96 });
    assert.deepEqual([offsetText(120), offsetText(-30), offsetText(999), offsetText(-7_360, 'de-DE')], ['+120 ms', '\u221230 ms', '+999 ms', '\u22127,36 s']);
    assert.deepEqual([typedOffset('0,5'), typedOffset('-2 s'), typedOffset('+250 ms'), typedOffset('x')], [500, -2_000, 250, null]);
});

test('The outline is a round contour: the same reach in every direction, on a ring and an inner ring', () => {
    const shadows = look.lookStyle({ ...look.Usual, edge: 'outline' })['--sub-edge'].split(', ').map(shadow => shadow.split(' ').slice(0, 2).map(parseFloat));
    const reach = shadows.map(([x, y]) => Math.hypot(x, y));
    const outer = reach.filter(length => length > 0.06);
    assert.ok(outer.length >= 24 && reach.length > outer.length);
    for (const length of outer) assert.ok(Math.abs(length - 0.08) < 0.001, String(length));
});
