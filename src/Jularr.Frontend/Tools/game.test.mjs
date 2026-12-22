import assert from 'node:assert/strict';
import { readFileSync } from 'node:fs';
import { runInNewContext } from 'node:vm';
import { test } from 'node:test';
import ts from './transpile.mjs';
import { Packages, target, tarEntries } from './emulator-assets.mjs';

const source = readFileSync(new URL('../Modules/Game/Game.ts', import.meta.url), 'utf8');
const script = ts.transpileModule(source, { compilerOptions: { module: ts.ModuleKind.CommonJS, target: ts.ScriptTarget.ES2022 } }).outputText;
const module = { exports: {} };
runInNewContext(script, { exports: module.exports, module, btoa, atob, Uint8Array, String, Math });
const { claimSaves, emulatorLanguage, toBase64, fromBase64, sameBytes } = module.exports;

test('the emulator speaks the page language where it has one', () => {
    assert.equal(emulatorLanguage('de'), 'de-GER');
    assert.equal(emulatorLanguage('pt-BR'), 'pt-BR');
    assert.equal(emulatorLanguage('nl'), 'en-US');
});

test('saves travel as base64 unchanged', () => {
    const bytes = Uint8Array.from({ length: 70_000 }, (_, index) => index % 251);
    const copy = fromBase64(toBase64(bytes));
    assert.equal(sameBytes(copy, bytes), true);
    assert.equal(sameBytes(undefined, bytes), false);
    assert.equal(sameBytes(copy.subarray(1), bytes), false);
});

test('only the pinned browser files of EmulatorJS are kept', () => {
    assert.equal(Packages.length, 14);
    assert.ok(Packages.every(([, integrity]) => integrity.startsWith('sha512-')));
    assert.equal(target('emulatorjs', 'package/data/loader.js'), 'data/loader.js');
    assert.equal(target('emulatorjs', 'package/LICENSE'), 'LICENSE');
    assert.equal(target('emulatorjs', 'package/build.js'), null);
    assert.equal(target('core-snes9x', 'package/snes9x-thread-legacy-wasm.data'), 'data/cores/snes9x-thread-legacy-wasm.data');
    assert.equal(target('core-snes9x', 'package/reports/snes9x.json'), 'data/cores/reports/snes9x.json');
    assert.equal(target('core-snes9x', 'package/../evil-wasm.data'), null);
    assert.equal(target('emulatorjs', 'package/data/../../evil.js'), null);
    assert.equal(target('core-snes9x', 'other/snes9x-wasm.data'), null);
});

test('tar entries are read with their ustar prefix', () => {
    const header = Buffer.alloc(512);
    header.write('file.txt', 0);
    header.write('package/data', 345);
    header.write('00000000005\0', 124);
    header.write('0', 156);
    const archive = Buffer.concat([header, Buffer.from('hello'), Buffer.alloc(507), Buffer.alloc(1024)]);
    const entries = [...tarEntries(archive)];
    assert.equal(entries.length, 1);
    assert.equal(entries[0].name, 'package/data/file.txt');
    assert.equal(entries[0].bytes.toString(), 'hello');
});

// The part of Emscripten's file system the exchange uses; it refuses what the real one would lose or reject.
function saveFolder(files = {}) {
    const folders = new Set(['/data', '/data/saves']);
    const contents = new Map();
    const parent = path => path.slice(0, path.lastIndexOf('/'));
    for (const [name, text] of Object.entries(files)) {
        const path = '/data/saves/' + name;
        for (let folder = parent(path); folder !== '/data/saves'; folder = parent(folder)) folders.add(folder);
        contents.set(path, text);
    }

    const exists = path => folders.has(path) || contents.has(path);
    return {
        readdir: folder => ['.', '..', ...[...folders, ...contents.keys()].filter(path => parent(path) === folder).map(path => path.slice(folder.length + 1))],
        stat: path => {
            assert.ok(exists(path), path);
            return { mode: folders.has(path) ? 0o040777 : 0o100666 };
        },
        mkdir: path => {
            assert.ok(!exists(path) && folders.has(parent(path)), path);
            folders.add(path);
        },
        rename: (from, to) => {
            assert.ok(exists(from) && !exists(to) && folders.has(parent(to)), from + ' -> ' + to);
            const moved = path => path === from || path.startsWith(from + '/') ? to + path.slice(from.length) : path;
            for (const folder of [...folders]) if (moved(folder) !== folder) { folders.delete(folder); folders.add(moved(folder)); }
            for (const [path, text] of [...contents]) if (moved(path) !== path) { contents.delete(path); contents.set(moved(path), text); }
        },
        readFile: path => new TextEncoder().encode(contents.get(path)),
        writeFile: (path, text) => contents.set(path, text),
        list: () => Object.fromEntries([...contents].map(([path, text]) => [path.slice('/data/saves/'.length), text]).sort())
    };
}

test('a folder without an owner becomes the first person\'s, and the same person finds it unchanged', () => {
    const files = saveFolder({ 'mGBA/one.srm': 'a' });
    assert.equal(claimSaves(files, '1'), true);
    assert.deepEqual(files.list(), { '.owner': '1', 'mGBA/one.srm': 'a' });
    assert.equal(claimSaves(files, '1'), false);
    assert.deepEqual(files.list(), { '.owner': '1', 'mGBA/one.srm': 'a' });
});

test('another person never sees the files, and each gets their own back', () => {
    const files = saveFolder({ '.owner': '1', 'mGBA/one.srm': 'a', 'melonDS/deep/two.sav': 'a2' });
    assert.equal(claimSaves(files, '2'), false);
    assert.deepEqual(files.list(), { '.owner': '2', '.people/1/mGBA/one.srm': 'a', '.people/1/melonDS/deep/two.sav': 'a2' });

    files.mkdir('/data/saves/mGBA');
    files.writeFile('/data/saves/mGBA/one.srm', 'b');
    claimSaves(files, '1');
    assert.deepEqual(files.list(), { '.owner': '1', '.people/2/mGBA/one.srm': 'b', 'mGBA/one.srm': 'a', 'melonDS/deep/two.sav': 'a2' });

    claimSaves(files, '2');
    assert.deepEqual(files.list(), { '.owner': '2', '.people/1/mGBA/one.srm': 'a', '.people/1/melonDS/deep/two.sav': 'a2', 'mGBA/one.srm': 'b' });
});

test('after an exchange that broke off, nothing is lost or overwritten', () => {
    const files = saveFolder({ '.owner': '1', 'mGBA/one.srm': 'newer', '.people/1/mGBA/one.srm': 'older', '.people/1/mGBA/two.srm': 'two' });
    claimSaves(files, '1');
    assert.deepEqual(files.list(), { '.owner': '1', '.people/1/mGBA/one.srm': 'older', 'mGBA/one.srm': 'newer', 'mGBA/two.srm': 'two' });
    claimSaves(files, '2');
    assert.deepEqual(files.list(), { '.owner': '2', '.people/1/mGBA/one.srm': 'newer', '.people/1/mGBA/one.srm.earlier': 'older', '.people/1/mGBA/two.srm': 'two' });
});
