import { test } from "node:test";
import assert from "node:assert/strict";
import { readFileSync } from "node:fs";
import { firefoxManifest } from "../scripts/firefox-manifest.mjs";

const manifest = JSON.parse(readFileSync(new URL("../manifest.json", import.meta.url), "utf8"));
const ids = JSON.parse(readFileSync(new URL("../ids.json", import.meta.url), "utf8"));
const ff = firefoxManifest(manifest, ids.firefox);

test("ids.json has a fixed gecko id", () => assert.match(ids.firefox, /^[a-z0-9.-]+@[a-z0-9.-]+$/));

test("background runs as a module script, not a service worker", () => {
  assert.deepEqual(ff.background, { scripts: ["background.js"], type: "module" });
});

test("gecko id and minimum version", () => {
  assert.equal(ff.browser_specific_settings.gecko.id, ids.firefox);
  assert.match(ff.browser_specific_settings.gecko.strict_min_version, /^\d+\.0$/);
});

test("no key and no Chromium-only permission", () => {
  assert.equal("key" in ff, false);
  assert.equal(ff.permissions.includes("downloads.ui"), false);
  assert.deepEqual(ff.permissions, manifest.permissions.filter((p) => p !== "downloads.ui"));
});

test("source manifest is left as it was", () => {
  assert.ok(manifest.key);
  assert.ok(manifest.background.service_worker);
  assert.ok(manifest.permissions.includes("downloads.ui"));
});

test("everything else is the same", () => {
  for (const k of ["manifest_version", "name", "version", "description", "host_permissions", "content_scripts", "action", "icons"]) {
    assert.deepEqual(ff[k], manifest[k], k);
  }
});

test("declares the data it hands to the Goatload app (AMO counts native messaging as transmission)", () => {
  assert.deepEqual(ff.browser_specific_settings.gecko.data_collection_permissions, {
    required: ["browsingActivity", "websiteActivity", "websiteContent"],
  });
});
