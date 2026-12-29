import assert from 'node:assert/strict';
import { readFileSync } from 'node:fs';
import { runInNewContext } from 'node:vm';
import { test } from 'node:test';
import ts from './transpile.mjs';

function load(name, needs = {}) {
    const source = readFileSync(new URL(`../Modules/Reader/${name}.ts`, import.meta.url), 'utf8');
    const exports = {};
    runInNewContext(ts.transpileModule(source, { compilerOptions: { module: ts.ModuleKind.CommonJS } }).outputText, { exports, require: id => needs[id] });
    return exports;
}
const bars = load('Bars');
const line = load('LineMath', { './ProgressMath': load('ProgressMath') });

test('pinned, the bars stay through every turn, rest and click', () => {
    for (const event of [{ kind: 'turn', fromBars: false }, { kind: 'middle' }, { kind: 'rested', panelOpen: false, keyboardInBars: false }, { kind: 'pointer', asks: false }]) {
        const next = bars.barStep({ shown: true, near: false }, event, true);
        assert.deepEqual([next.state.shown, next.clock], [true, 'stop'], event.kind);
    }
});

test('the line shows where chapters begin and tints the one being read; a book of one chapter keeps the plain line', () => {
    assert.equal(line.chapterGroove([0], .3, false), '');
    const groove = line.chapterGroove([0, .25, .5], .3, false);
    assert.equal(groove.split('var(--surface)').length - 1, 2);
    assert.match(groove, /45%, transparent\) calc\(25\.000% \+ 4\.50px\) calc\(50\.000% \+ 0\.00px\)/);
    assert.match(line.chapterGroove([0, .5], 0, true), /to left/);
    const many = Array.from({ length: 70 }, (_, index) => index / 70);
    assert.equal(line.chapterGroove(many, 0, false, 200).split('var(--surface)').length - 1, 23);
});

test('a mouse asks for the bars only at the top or the bottom of the window', () => {
    for (const y of [0, 71, 829, 900]) assert.equal(bars.asksForBars(y, 900), true, String(y));
    for (const y of [72, 450, 828, -1, 901]) assert.equal(bars.asksForBars(y, 900), false, String(y));
    assert.deepEqual([.1, .34, .5, .66, .9].map(bars.clickSide), [-1, 0, 0, 0, 1]);
});

test('the bars go after the pointer left them or at a turn, never come by moving or turning, and stay while a panel is open', () => {
    const step = (state, event) => bars.barStep(state, event);
    const hidden = { shown: false, near: false }, shown = { shown: true, near: false };
    assert.equal(step(hidden, { kind: 'pointer', asks: false }).state.shown, false);
    assert.equal(step(hidden, { kind: 'turn', fromBars: false }).state.shown, false);
    const over = step(hidden, { kind: 'pointer', asks: true });
    assert.deepEqual([over.state.shown, over.state.near, over.clock], [true, true, 'stop']);
    assert.equal(step(over.state, { kind: 'pointer', asks: false }).clock, 'start');
    // moving on elsewhere does not start the two seconds again
    assert.equal(step(shown, { kind: 'pointer', asks: false }).clock, 'keep');
    assert.equal(step(shown, { kind: 'rested', panelOpen: false, keyboardInBars: false }).state.shown, false);
    assert.equal(step(shown, { kind: 'rested', panelOpen: true, keyboardInBars: false }).state.shown, true);
    assert.equal(step(shown, { kind: 'rested', panelOpen: false, keyboardInBars: true }).state.shown, true);
    assert.equal(step(shown, { kind: 'turn', fromBars: false }).state.shown, false);
    assert.equal(step(shown, { kind: 'turn', fromBars: true }).state.shown, true);
    assert.equal(step(shown, { kind: 'panel-closed' }).clock, 'start');
    assert.equal(step(hidden, { kind: 'middle' }).state.shown, true);
    assert.equal(step(shown, { kind: 'middle' }).state.shown, false);
    assert.equal(step(hidden, { kind: 'keyboard' }).state.shown, true);
});

test('a place on the line lands on a page of the counted book, before that only on one of the open chapter', () => {
    const book = { offsets: [0, 100, 300], total: 400, counts: [2, 8, 4], section: 1, pages: 8 };
    const at = (fraction, change = {}) => { const found = line.landing({ ...book, ...change }, fraction); return [found.section, found.page]; };
    assert.deepEqual(at(0), [0, 1]);
    assert.deepEqual(at(.25), [1, 3]);
    assert.deepEqual(at(.5), [1, 7]);
    assert.deepEqual(at(1), [2, 14]);
    assert.deepEqual(at(.5, { counts: undefined }), [1, 5]);
    assert.deepEqual(at(.9, { counts: undefined }), [2, undefined]);
});

test('the card stands over its place and never outside the line, from the right in a book read that way', () => {
    assert.equal(line.cardPlace(.5, 1000, 100, false), 450);
    assert.equal(line.cardPlace(0, 1000, 100, false), 0);
    assert.equal(line.cardPlace(1, 1000, 100, false), 900);
    assert.equal(line.cardPlace(.25, 1000, 100, true), 700);
});
