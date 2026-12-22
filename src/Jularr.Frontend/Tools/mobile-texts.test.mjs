// The phone app's texts come from the server (keys mobile.*). Its strings.xml files keep the same words for the time before a
// server is known, so both sides must stay alike: same keys, same English and German, Android placeholders %1$s as the server's {0}.
import assert from "node:assert/strict";
import fs from "node:fs";
import path from "node:path";
import test from "node:test";

const root = path.resolve(import.meta.dirname, "..", "..", "..");
const res = path.join(root, "clients", "android", "app-mobile", "src", "main", "res");
const localization = path.join(root, "src", "Jularr.Frontend", "Localization");
const source = fs.readFileSync(path.join(localization, "UiResources.cs"), "utf8");
const catalog = JSON.parse(fs.readFileSync(path.join(localization, "Catalogs", "de.json"), "utf8")).texts;

const decode = text => text.replace(/\\'/g, "'").replace(/&lt;/g, "<").replace(/&gt;/g, ">").replace(/&amp;/g, "&");
const serverForm = text => decode(text)
  .replace(/%(\d+)\$[-#+ 0,(]*\d*(?:\.\d+)?[a-zA-Z]/g, (_, index) => `{${Number(index) - 1}}`)
  .replace(/%%/g, "%");
const app = folder => new Map([...fs.readFileSync(path.join(res, folder, "strings.xml"), "utf8")
  .matchAll(/<string name="mobile_([a-z0-9_]+)"[^>]*>([^<]*)<\/string>/g)].map(m => [`mobile.${m[1]}`, serverForm(m[2])]));

const english = app("values");
const german = app("values-de");
const server = new Map([...source.matchAll(/new\("(mobile\.[a-z0-9_]+)",\s*"((?:\\.|[^"\\])*)"\)/g)].map(m => [m[1], JSON.parse(`"${m[2]}"`)]));
const translated = Object.entries(catalog).filter(([key]) => key.startsWith("mobile."));

test("every phone text is on the server with the same English", () => {
  assert.ok(english.size > 0);
  const differ = [...english].filter(([key, text]) => server.get(key) !== text).map(([key]) => key);
  assert.deepEqual(differ, [], "Add or update these keys in Localization/UiResources.cs");
});

test("every phone text has the same German in the app and the catalog", () => {
  assert.deepEqual([...german.keys()].sort(), [...english.keys()].sort());
  const differ = [...german].filter(([key, text]) => catalog[key]?.[1] !== text || catalog[key][0] !== english.get(key)).map(([key]) => key);
  assert.deepEqual(differ, [], "Add or update these keys in Localization/Catalogs/de.json and values-de/strings.xml");
});

test("the server has no phone text the app does not know", () => {
  assert.deepEqual([...server.keys()].filter(key => !english.has(key)), []);
  assert.deepEqual(translated.map(([key]) => key).filter(key => !english.has(key)), []);
});
