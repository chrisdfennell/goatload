// Chromium extension ID from the manifest "key": SHA-256 of the public key DER, first 16 bytes, hex digits 0-f -> a-p.
// CLI: node extension/scripts/ext-id.mjs  -> prints the ID of manifest.json's key.
import { createHash } from "node:crypto";
import { readFileSync } from "node:fs";
import { pathToFileURL } from "node:url";

export function extensionId(base64SpkiDer) {
  const hex = createHash("sha256").update(Buffer.from(base64SpkiDer, "base64")).digest("hex").slice(0, 32);
  return [...hex].map((c) => String.fromCharCode(97 + parseInt(c, 16))).join("");
}

if (process.argv[1] && import.meta.url === pathToFileURL(process.argv[1]).href) {
  const manifest = JSON.parse(readFileSync(new URL("../manifest.json", import.meta.url)));
  if (!manifest.key) throw new Error("manifest.json has no key: run scripts/make-key.mjs first");
  console.log(extensionId(manifest.key));
}
