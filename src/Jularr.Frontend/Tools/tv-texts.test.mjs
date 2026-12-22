// The TV app's texts come from the server (keys tv.*). Its strings.xml keeps the same English as the fallback for an old or
// unreachable server, so both lists must stay alike: same keys, same English, Android placeholders %1$s as the server's {0}.
import assert from "node:assert/strict";
import fs from "node:fs";
import path from "node:path";
import test from "node:test";

const root = path.resolve(import.meta.dirname, "..", "..", "..");
const xml = fs.readFileSync(path.join(root, "clients", "android", "app-tv", "src", "main", "res", "values", "strings.xml"), "utf8");
const source = fs.readFileSync(path.join(root, "src", "Jularr.Frontend", "Localization", "UiResources.cs"), "utf8");

const decode = text => text.replace(/\\'/g, "'").replace(/&lt;/g, "<").replace(/&gt;/g, ">").replace(/&amp;/g, "&");
const serverForm = text => decode(text)
  .replace(/%(\d+)\$[-#+ 0,(]*\d*(?:\.\d+)?[a-zA-Z]/g, (_, index) => `{${Number(index) - 1}}`)
  .replace(/%%/g, "%");

const app = new Map([...xml.matchAll(/<string name="tv_([a-z0-9_]+)"[^>]*>([^<]*)<\/string>/g)].map(m => [`tv.${m[1]}`, serverForm(m[2])]));
const server = new Map([...source.matchAll(/new\("(tv\.[a-z0-9_]+)",\s*"((?:\\.|[^"\\])*)"\)/g)].map(m => [m[1], JSON.parse(`"${m[2]}"`)]));

test("every TV text is on the server with the same English", () => {
  const differ = [...app].filter(([key, text]) => server.get(key) !== text).map(([key]) => key);
  assert.deepEqual(differ, [], "Add or update these keys in Localization/UiResources.cs (and de.json)");
});

test("the server has no TV text the app does not know", () => {
  assert.deepEqual([...server.keys()].filter(key => !app.has(key)), []);
});
