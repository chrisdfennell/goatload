import { test } from "node:test";
import assert from "node:assert/strict";
import { readdirSync, readFileSync } from "node:fs";
import { fileURLToPath } from "node:url";

const store = fileURLToPath(new URL("../../store/", import.meta.url));
const files = readdirSync(store).filter((f) => f.endsWith(".md"));
const manifest = JSON.parse(readFileSync(new URL("../manifest.json", import.meta.url), "utf8"));

test("store text has every file", () => {
  assert.deepEqual(files.sort(), ["chrome-listing.md", "edge-listing.md", "firefox-listing.md", "privacy.md"]);
});

test("store text names no site or domain", () => {
  for (const f of files) {
    const text = readFileSync(store + f, "utf8");
    assert.doesNotMatch(text, /\b[a-z0-9-]+\.(com|net|org|tv|xxx|io|co|me)\b/i, f);
    assert.doesNotMatch(text, /https?:\/\//i, f);
  }
});

test("listing is Hidden and has a line for every manifest permission", () => {
  const text = readFileSync(store + "edge-listing.md", "utf8");
  assert.match(text, /Hidden/);
  for (const p of [...manifest.permissions, "host access"]) assert.ok(text.includes("`" + p + "`"), p);
});

test("Chrome listing is Unlisted, has a single purpose and a justification for every manifest permission", () => {
  const text = readFileSync(store + "chrome-listing.md", "utf8");
  assert.match(text, /Unlisted/);
  assert.match(text, /## Single purpose/);
  for (const p of [...manifest.permissions, "host permission"]) assert.ok(text.includes("`" + p + "`"), p);
});
