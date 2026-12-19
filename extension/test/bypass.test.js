import { test } from "node:test";
import assert from "node:assert/strict";
import { createBypass } from "../lib/bypass.js";

test("consumed once", () => {
  const b = createBypass(() => 0);
  b.add("https://x.test/a.zip");
  assert.equal(b.consume("https://x.test/a.zip"), true);
  assert.equal(b.consume("https://x.test/a.zip"), false);
  assert.equal(b.consume("https://x.test/other"), false);
});

test("expired after 10 001 ms", () => {
  let now = 1000;
  const b = createBypass(() => now);
  b.add("https://x.test/a.zip");
  now += 10_001;
  assert.equal(b.consume("https://x.test/a.zip"), false);
});

test("still valid at 10 000 ms", () => {
  let now = 0;
  const b = createBypass(() => now);
  b.add("https://x.test/a.zip");
  now = 10_000;
  assert.equal(b.consume("https://x.test/a.zip"), true);
});
