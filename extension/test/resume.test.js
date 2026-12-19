import { test } from "node:test";
import assert from "node:assert/strict";
import { resumeOrRestart } from "../lib/resume.js";

function fakeApi({ resumeThrows = false } = {}) {
  const listeners = new Set();
  const calls = [];
  const api = {
    search: async ({ id }) => [{ id, url: "https://x.test/f.zip", cookieStoreId: "firefox-container-1" }],
    resume: async (id) => { calls.push(["resume", id]); if (resumeThrows) throw new Error("cannot resume"); },
    erase: async (q) => { calls.push(["erase", q]); },
    download: async (opts) => { calls.push(["download", opts]); return 99; },
    onChanged: { addListener: (f) => listeners.add(f), removeListener: (f) => listeners.delete(f) },
  };
  const emit = async (d) => { for (const f of [...listeners]) f(d); await new Promise((r) => setTimeout(r, 0)); };
  const bypassed = [];
  return { api, calls, emit, listeners, bypass: { add: (u) => bypassed.push(u) }, bypassed };
}

const restarted = [["erase", { id: 7 }], ["download", { url: "https://x.test/f.zip", cookieStoreId: "firefox-container-1" }]];

test("a resumed download that completes is left alone", async () => {
  const f = fakeApi();
  await resumeOrRestart(f.api, f.bypass)(7);
  await f.emit({ id: 7, state: { previous: "interrupted", current: "in_progress" } });
  await f.emit({ id: 7, state: { previous: "in_progress", current: "complete" } });
  assert.deepEqual(f.calls, [["resume", 7]]);
  assert.equal(f.listeners.size, 0);
});

test("a resume the server refuses (no range support) restarts the download, bypassed", async () => {
  const f = fakeApi();
  await resumeOrRestart(f.api, f.bypass)(7);
  await f.emit({ id: 7, state: { previous: "in_progress", current: "interrupted" }, error: { previous: null, current: "NETWORK_FAILED" } });
  assert.deepEqual(f.calls, [["resume", 7], ...restarted]);
  assert.deepEqual(f.bypassed, ["https://x.test/f.zip"]);
  assert.equal(f.listeners.size, 0);
});

test("the error can come in its own event after the state change", async () => {
  const f = fakeApi();
  await resumeOrRestart(f.api, f.bypass)(7);
  await f.emit({ id: 7, state: { previous: "in_progress", current: "interrupted" } });
  await f.emit({ id: 7, error: { previous: null, current: "SERVER_FAILED" } });
  assert.deepEqual(f.calls, [["resume", 7], ...restarted]);
});

test("the user pausing or cancelling it is not a failure", async () => {
  const f = fakeApi();
  await resumeOrRestart(f.api, f.bypass)(7);
  await f.emit({ id: 7, state: { previous: "in_progress", current: "interrupted" }, paused: { previous: false, current: true } });
  await f.emit({ id: 7, error: { previous: null, current: "USER_CANCELED" } });
  assert.deepEqual(f.calls, [["resume", 7]]);
  assert.equal(f.listeners.size, 0);
});

test("other downloads' changes are ignored", async () => {
  const f = fakeApi();
  await resumeOrRestart(f.api, f.bypass)(7);
  await f.emit({ id: 8, error: { previous: null, current: "NETWORK_FAILED" } });
  assert.deepEqual(f.calls, [["resume", 7]]);
  await f.emit({ id: 7, state: { previous: "in_progress", current: "complete" } });
});

test("a download that can't be resumed at all is restarted", async () => {
  const f = fakeApi({ resumeThrows: true });
  await resumeOrRestart(f.api, f.bypass)(7);
  assert.deepEqual(f.calls, [["resume", 7], ...restarted]);
  assert.equal(f.listeners.size, 0);
});

test("Firefox rejecting resume() as well as reporting the failure restarts it only once", async () => {
  const f = fakeApi();
  f.api.resume = async (id) => {
    f.calls.push(["resume", id]);
    for (const l of [...f.listeners]) l({ id, state: { previous: "in_progress", current: "interrupted" }, error: { previous: null, current: "NETWORK_FAILED" } });
    throw new Error("Download failed");
  };
  await resumeOrRestart(f.api, f.bypass)(7);
  await new Promise((r) => setTimeout(r, 0));
  assert.deepEqual(f.calls, [["resume", 7], ...restarted]);
});
