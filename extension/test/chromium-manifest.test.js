import { test } from "node:test";
import assert from "node:assert/strict";
import { readFileSync } from "node:fs";
import { chromiumManifest } from "../scripts/chromium-manifest.mjs";

const manifest = JSON.parse(readFileSync(new URL("../manifest.json", import.meta.url), "utf8"));
const store = chromiumManifest(manifest);

test("store manifest has no key (the store assigns the ID; a new item with a key is refused)", () => {
  assert.equal("key" in store, false);
  assert.ok(manifest.key, "source keeps the dev key");
});

test("everything else is unchanged", () => {
  const { key, ...rest } = manifest;
  assert.deepEqual(store, rest);
});

test("description over 132 characters is refused", () => {
  assert.throws(() => chromiumManifest({ ...manifest, description: "x".repeat(133) }), /132/);
  assert.ok(manifest.description.length <= 132);
});

test("name over 75 characters is refused", () => {
  assert.throws(() => chromiumManifest({ ...manifest, name: "x".repeat(76) }), /75/);
});

test("version must be 1-4 dot-separated integers", () => {
  assert.throws(() => chromiumManifest({ ...manifest, version: "1.0.0-beta" }), /version/);
  assert.throws(() => chromiumManifest({ ...manifest, version: "1.0.0.0.1" }), /version/);
  assert.doesNotThrow(() => chromiumManifest({ ...manifest, version: "1.2.3.4" }));
});

test("update_url is refused (the store sets it)", () => {
  assert.throws(() => chromiumManifest({ ...manifest, update_url: "x" }), /update_url/);
});
