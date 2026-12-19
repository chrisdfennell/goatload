// Pins the extension ID: writes a fresh public key into manifest.json "key". Run once.
// The private key is thrown away; loading unpacked doesn't need it. --force replaces an existing key (changes the ID).
import { generateKeyPairSync } from "node:crypto";
import { readFileSync, writeFileSync } from "node:fs";

const file = new URL("../manifest.json", import.meta.url);
const manifest = JSON.parse(readFileSync(file));
if (manifest.key && !process.argv.includes("--force")) {
  console.error("manifest.json already has a key; pass --force to replace it (the extension ID will change).");
  process.exit(1);
}
const { publicKey } = generateKeyPairSync("rsa", { modulusLength: 2048, publicKeyEncoding: { type: "spki", format: "der" }, privateKeyEncoding: { type: "pkcs8", format: "der" } });
manifest.key = Buffer.from(publicKey).toString("base64");
writeFileSync(file, JSON.stringify(manifest, null, 2) + "\n");
console.log("key written");
