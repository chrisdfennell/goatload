// The Firefox manifest from the Chromium one: event-page background (Firefox has no extension service
// workers), the gecko id, no "key" and no Chromium-only permission.
// CLI: node extension/scripts/firefox-manifest.mjs <manifest.json>  -> rewrites that file in place
//      (the staged copy pack-extension.ps1 makes, never the source).
import { readFileSync, writeFileSync } from "node:fs";
import { pathToFileURL } from "node:url";

// Firefox 142: data_collection_permissions on desktop (140) and Android (142), which AMO asks for; also covers
// storage.session (115), module background scripts (112) and MV3 host access granted at install (127).
const MIN_VERSION = "142.0";
const CHROMIUM_ONLY = new Set(["downloads.ui"]);

export function firefoxManifest(manifest, geckoId) {
  const { key, background, ...rest } = manifest;
  return {
    ...rest,
    background: { scripts: [background.service_worker], type: background.type },
    permissions: manifest.permissions.filter((p) => !CHROMIUM_ONLY.has(p)),
    browser_specific_settings: {
      gecko: {
        id: geckoId,
        strict_min_version: MIN_VERSION,
        // AMO's policy counts data sent to a native app as transmission, even one on this PC: Goatload gets
        // page and download URLs (browsingActivity), downloads (websiteActivity), cookies and titles (websiteContent).
        data_collection_permissions: { required: ["browsingActivity", "websiteActivity", "websiteContent"] },
      },
    },
  };
}

if (process.argv[1] && import.meta.url === pathToFileURL(process.argv[1]).href) {
  const path = process.argv[2];
  if (!path) throw new Error("usage: firefox-manifest.mjs <manifest.json>");
  const ids = JSON.parse(readFileSync(new URL("../ids.json", import.meta.url), "utf8"));
  if (!ids.firefox) throw new Error("ids.json has no firefox id");
  const manifest = JSON.parse(readFileSync(path, "utf8"));
  writeFileSync(path, JSON.stringify(firefoxManifest(manifest, ids.firefox), null, 2) + "\n");
}
