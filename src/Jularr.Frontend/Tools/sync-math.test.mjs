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
