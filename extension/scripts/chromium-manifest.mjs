// The Chrome Web Store / Edge Add-ons manifest from the source one: no "key" (the store assigns its own ID and
// refuses a new item whose manifest has one), and the store's limits checked before upload rather than at it.
// CLI: node extension/scripts/chromium-manifest.mjs <manifest.json>  -> rewrites that file in place
//      (the staged copy pack-extension.ps1 makes, never the source).
import { readFileSync, writeFileSync } from "node:fs";
import { pathToFileURL } from "node:url";

export function chromiumManifest(manifest) {
  const { key, ...store } = manifest;
  if (store.name.length > 75) throw new Error("name is over 75 characters");
  if (store.description.length > 132) throw new Error("description is over 132 characters");
  if (!/^\d+(\.\d+){0,3}$/.test(store.version)) throw new Error(`version ${store.version} is not 1-4 integers`);
  if ("update_url" in store) throw new Error("update_url must not be set; the store sets it");
  return store;
}

if (process.argv[1] && import.meta.url === pathToFileURL(process.argv[1]).href) {
  const path = process.argv[2];
  if (!path) throw new Error("usage: chromium-manifest.mjs <manifest.json>");
  writeFileSync(path, JSON.stringify(chromiumManifest(JSON.parse(readFileSync(path, "utf8"))), null, 2) + "\n");
}
