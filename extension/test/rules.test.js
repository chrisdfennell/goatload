import { test } from "node:test";
import assert from "node:assert/strict";
import { shouldCatch, DEFAULT_RULES } from "../lib/rules.js";

const item = (o) => ({ url: "https://x.test/a.zip", finalUrl: "https://x.test/a.zip", filename: "", totalBytes: 0, fileSize: -1, ...o });

test("defaults", () => assert.deepEqual(DEFAULT_RULES, { minBytes: 1048576, excludedExts: [] }));
test("small known size skipped", () => assert.equal(shouldCatch(item({ totalBytes: 500000 }), DEFAULT_RULES), false));
test("small fileSize skipped when totalBytes unknown", () => assert.equal(shouldCatch(item({ fileSize: 500000 }), DEFAULT_RULES), false));
test("large file caught", () => assert.equal(shouldCatch(item({ totalBytes: 5_000_000 }), DEFAULT_RULES), true));
test("unknown size caught", () => assert.equal(shouldCatch(item({ totalBytes: 0, fileSize: -1 }), DEFAULT_RULES), true));
test("excluded type skipped", () =>
  assert.equal(shouldCatch(item({ filename: "C:\\x\\A.PDF", totalBytes: 5_000_000 }), { minBytes: 1048576, excludedExts: ["pdf"] }), false));
test("ext from url when no filename", () =>
  assert.equal(shouldCatch(item({ url: "https://x.test/dl/report.PDF?x=1", finalUrl: "" }), { minBytes: 0, excludedExts: ["pdf"] }), false));
test("double extension kept", () => {
  const rules = { minBytes: 0, excludedExts: ["tar.gz"] };
  assert.equal(shouldCatch(item({ filename: "/home/a.tar.gz" }), rules), false);
  assert.equal(shouldCatch(item({ filename: "/home/a.gz" }), rules), true);
});
test("missing rules fall back to defaults", () => assert.equal(shouldCatch(item({ totalBytes: 10 }), undefined), false));
