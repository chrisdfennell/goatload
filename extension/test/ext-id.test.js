import { test } from "node:test";
import assert from "node:assert/strict";
import { readFileSync } from "node:fs";
import { extensionId } from "../scripts/ext-id.mjs";

const manifest = JSON.parse(readFileSync(new URL("../manifest.json", import.meta.url)));
const ids = JSON.parse(readFileSync(new URL("../ids.json", import.meta.url)));

test("id is 32 chars a-p", () => assert.match(extensionId(manifest.key), /^[a-p]{32}$/));
test("id is stable for the committed key", () => assert.equal(extensionId(manifest.key), ids.unpacked));
test("known vector: empty input", () => {
  // SHA-256("") = e3b0c442 98fc1c14 9afbf4c8 996fb924 ..., each hex digit mapped 0-f -> a-p.
  assert.equal(extensionId(""), "odlameecjipmbmbejkplpemijjgpljce");
});
test("store ids are null or a Chromium id", () => {
  for (const k of ["edgeStore", "chromeStore"]) {
    assert.ok(k in ids, k);
    if (ids[k] !== null) assert.match(ids[k], /^[a-p]{32}$/, k);
  }
});
