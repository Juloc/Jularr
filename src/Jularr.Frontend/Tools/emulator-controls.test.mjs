import assert from 'node:assert/strict';
import { readFileSync } from 'node:fs';
import { test } from 'node:test';
import { defaults, keyNames } from '../../Jularr.Web/Assets/game-controls-logic.js';

// The play page's copy of the emulator's table. It stands here because only this folder's build brings the emulator's files ("npm run build" comes before "npm test").
const emulator = readFileSync(new URL('../wwwroot/emulator/data/src/emulator.js', import.meta.url), 'utf8');

test('the default controls and the key names of the play page are the emulator\'s own', () => {
    const controls = emulator.slice(emulator.indexOf('this.defaultControllers = {'), emulator.indexOf('this.keyMap = {'));
    const first = controls.slice(0, controls.indexOf('1: {},'));
    for (const [button, key] of Object.entries(defaults.keyboard)) {
        const found = new RegExp(`\\b${button}: \\{\\s*"value": "([^"]*)",?\\s*"value2": "([^"]*)"`).exec(first);
        assert.ok(found, `button ${button}`);
        assert.equal(key, found[1], `key of ${button}`);
        assert.equal(defaults.gamepad[button], found[2], `gamepad of ${button}`);
    }

    const map = emulator.slice(emulator.indexOf('this.keyMap = {'), emulator.indexOf('setupKeys() {'));
    const theirs = Object.fromEntries([...map.matchAll(/(\d+): "([^"]*)"/g)].map(found => [found[1], found[2]]).filter(([code]) => code !== '0'));
    assert.deepEqual(keyNames, theirs);
});
