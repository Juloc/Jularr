import assert from 'node:assert/strict';
import { readFileSync } from 'node:fs';
import { runInNewContext } from 'node:vm';
import { test } from 'node:test';
import ts from './transpile.mjs';

const source = readFileSync(new URL('../Modules/Player/MiniDock.ts', import.meta.url), 'utf8');
const script = ts.transpileModule(source, { compilerOptions: { module: ts.ModuleKind.CommonJS } }).outputText;
const exports = {};
runInNewContext(script, { exports, URL });

test('The small player leads back to the page one came from, else to the title', () => {
    const here = 'https://example.com/watch/5';
    const back = previous => exports.cameFrom(previous, here, '/title/1');
    assert.equal(back('https://example.com/library?sort=name'), '/library?sort=name');
    assert.equal(back(undefined), '/title/1');
    assert.equal(back(''), '/title/1');
    assert.equal(back('https://example.com/watch/4'), '/title/1');
    assert.equal(back('https://example.com/listen'), '/title/1');
    assert.equal(back('https://example.com/reader/7?s=2'), '/title/1');
    assert.equal(back('https://example.com/sign-in?next=%2F'), '/title/1');
    assert.equal(back('https://elsewhere.example.com/library'), '/title/1');
});
