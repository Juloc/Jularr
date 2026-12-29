import assert from 'node:assert/strict';
import { readFileSync } from 'node:fs';
import { runInNewContext } from 'node:vm';
import { test } from 'node:test';
import ts from './transpile.mjs';

const source = readFileSync(new URL('../Modules/Player/Waveform.ts', import.meta.url), 'utf8');
const exports = {};
runInNewContext(ts.transpileModule(source, { compilerOptions: { module: ts.ModuleKind.CommonJS } }).outputText, { exports, require: () => ({}), Uint8Array, Math });
const levels = peaks => ({ ...exports.levels(Uint8Array.from(peaks)) });

test('The wave fills the ruler with a quiet film as with a loud one, and an even sound stays even', () => {
    // voices at 60 over a noise of 20, and the same twice as loud
    const quiet = Array.from({ length: 200 }, (_, at) => at % 4 === 0 ? 60 : 20);
    assert.deepEqual(levels(quiet), { floor: 20, top: 60 });
    assert.deepEqual(levels(quiet.map(peak => peak * 2)), { floor: 40, top: 120 });
    assert.deepEqual(levels(Array(100).fill(180)), { floor: 0, top: 180 });
    assert.deepEqual(levels(Array(100).fill(0)), { floor: 0, top: 24 });
    assert.deepEqual(levels([]), { floor: 0, top: 24 });
});
