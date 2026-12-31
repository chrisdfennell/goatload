import { test } from "node:test";
import assert from "node:assert/strict";
import { createCatcher, createNameHolder, buildCatchMessage, createMenuClick, MENUS } from "../lib/catch.js";
import { createBypass } from "../lib/bypass.js";

const big = (o = {}) => ({
  id: 7, state: "in_progress", url: "https://x.test/big.iso", finalUrl: "https://cdn.x.test/big.iso",
  referrer: "https://x.test/page", filename: "C:\\Users\\me\\Downloads\\big.iso", totalBytes: 5_000_000, fileSize: 5_000_000,
  mime: "application/octet-stream", ...o,
});

function setup(reply, o = {}) {
  const calls = [];
  const sent = [];
  let rules = { minBytes: 1048576, excludedExts: [] };
  const deps = {
    downloads: {
      pause: async (id) => calls.push(["pause", id]),
      resume: async (id) => calls.push(["resume", id]),
      cancel: async (id) => calls.push(["cancel", id]),
      erase: async (q) => calls.push(["erase", q.id]),
      setUi: async (enabled) => calls.push(["ui", enabled]),
    },
    sendNative: (msg) => { sent.push(msg); return typeof reply === "function" ? reply(msg) : Promise.resolve(reply); },
    getCookies: async () => "sid=1",
    getWindow: async () => ({ left: 10, top: 20, width: 800, height: 600, id: 3, focused: true }),
    getRules: async () => rules,
    setRules: async (r) => { rules = r; },
    bypass: createBypass(() => 0),
    userAgent: "UA/1",
    timeoutMs: 20,
    ...o,
  };
  return { onCreated: createCatcher(deps), calls, sent, deps, rules: () => rules };
}

const names = (calls) => calls.filter((c) => c[0] !== "ui").map((c) => c[0]);
const ui = (calls) => calls.filter((c) => c[0] === "ui").map((c) => c[1]);

test("accepted → cancel and erase, never resume", async () => {
  const s = setup({ ok: true, accepted: true, rules: { minBytes: 5, excludedExts: ["pdf"] } });
  await s.onCreated(big());
  assert.deepEqual(names(s.calls), ["pause", "cancel", "erase"]);
  assert.deepEqual(s.rules(), { minBytes: 5, excludedExts: ["pdf"] });
  assert.equal(s.sent.length, 1);
});

test("timeout → resume, never cancel", async () => {
  const s = setup(() => new Promise(() => {}));
  await s.onCreated(big());
  assert.deepEqual(names(s.calls), ["pause", "resume"]);
});

test("host error → resume", async () => {
  const s = setup(() => Promise.reject(new Error("Specified native messaging host not found.")));
  await s.onCreated(big());
  assert.deepEqual(names(s.calls), ["pause", "resume"]);
});

test("app unreachable or not accepted → resume", async () => {
  for (const reply of [{ ok: false, error: "app-unreachable" }, { ok: true, accepted: false }, undefined]) {
    const s = setup(reply);
    await s.onCreated(big());
    assert.deepEqual(names(s.calls), ["pause", "resume"]);
  }
});

test("Goatload answered → browser download pop-up off, so the next catch doesn't flash it", async () => {
  for (const reply of [{ ok: true, accepted: true }, { ok: true, accepted: false }]) {
    const s = setup(reply);
    await s.onCreated(big());
    assert.deepEqual(ui(s.calls), [false]);
  }
});

test("Goatload unreachable → browser download pop-up back on, the browser keeps the file", async () => {
  for (const reply of [() => Promise.reject(new Error("host not found")), () => new Promise(() => {}), { ok: false, error: "app-unreachable" }, undefined]) {
    const s = setup(reply);
    await s.onCreated(big());
    assert.deepEqual(ui(s.calls), [true]);
    assert.deepEqual(names(s.calls), ["pause", "resume"]);
  }
});

test("setUi failing (older browser) never loses the download", async () => {
  const s = setup(() => Promise.reject(new Error("x")));
  s.deps.downloads.setUi = async () => { throw new Error("not supported"); };
  const onCreated = createCatcher(s.deps);
  await onCreated(big());
  assert.deepEqual(names(s.calls), ["pause", "resume"]);
});

test("small file → not paused, not sent", async () => {
  const s = setup({ ok: true, accepted: true });
  await s.onCreated(big({ totalBytes: 1000, fileSize: 1000 }));
  assert.deepEqual(s.calls, []);
  assert.equal(s.sent.length, 0);
});

test("bypassed url → untouched", async () => {
  const s = setup({ ok: true, accepted: true });
  s.deps.bypass.add("https://x.test/big.iso");
  await s.onCreated(big());
  assert.deepEqual(s.calls, []);
  assert.equal(s.sent.length, 0);
  await s.onCreated(big()); // consumed: the next one is caught
  assert.equal(s.sent.length, 1);
});

test("bypass matches the final url too", async () => {
  const s = setup({ ok: true, accepted: true });
  s.deps.bypass.add("https://cdn.x.test/big.iso");
  await s.onCreated(big());
  assert.equal(s.sent.length, 0);
});

test("blob: url → untouched", async () => {
  const s = setup({ ok: true, accepted: true });
  await s.onCreated(big({ url: "blob:https://x.test/1234", finalUrl: "blob:https://x.test/1234" }));
  await s.onCreated(big({ url: "data:application/zip;base64,AAAA", finalUrl: "" }));
  assert.deepEqual(s.calls, []);
});

test("not in progress → untouched", async () => {
  const s = setup({ ok: true, accepted: true });
  await s.onCreated(big({ state: "complete" }));
  assert.deepEqual(s.calls, []);
});

test("message has exactly the documented keys", async () => {
  const s = setup({ ok: true, accepted: true });
  await s.onCreated(big());
  const m = s.sent[0];
  assert.deepEqual(Object.keys(m).sort(),
    ["cookies", "fileSize", "filename", "finalUrl", "mime", "private", "referrer", "type", "url", "userAgent", "window"].sort());
  assert.deepEqual(m, {
    type: "catch", url: "https://x.test/big.iso", finalUrl: "https://cdn.x.test/big.iso", referrer: "https://x.test/page",
    filename: "big.iso", fileSize: 5_000_000, mime: "application/octet-stream", cookies: "sid=1", userAgent: "UA/1",
    window: { left: 10, top: 20, width: 800, height: 600 }, private: false,
  });
});

test("buildCatchMessage: unknown size and name", () => {
  const m = buildCatchMessage({ url: "https://x.test/a", filename: "", totalBytes: 0, fileSize: -1 }, { cookies: null, userAgent: "UA", window: null, private: false });
  assert.equal(m.filename, "");
  assert.equal(m.fileSize, null);
  assert.equal(m.window, null);
  assert.equal(m.finalUrl, null);
  assert.equal(m.referrer, null);
});

function menuSetup(reply, grabbed = true) {
  const sent = [];
  const grabs = [];
  const downloads = [];
  const told = [];
  const onClicked = createMenuClick({
    sendNative: async (msg) => { sent.push(msg); return reply; },
    getCookies: async () => "sid=1",
    getWindow: async () => null,
    setRules: async () => {},
    bypass: createBypass(() => 0),
    download: async (url) => downloads.push(url),
    grabVideo: async (tabId, o) => { grabs.push([tabId, o]); return grabbed; },
    tellNotRunning: async (tabId) => told.push(tabId),
    userAgent: "UA/1",
  });
  return { onClicked, sent, grabs, downloads, told };
}

const menuFor = (context, isPrivate) => MENUS.find((m) => m.contexts.includes(context) && m.private === isPrivate);

test("private menu sends private:true (link)", async () => {
  const s = menuSetup({ ok: true, accepted: true });
  await s.onClicked({ menuItemId: menuFor("link", true).id, linkUrl: "https://example.com/a.zip", pageUrl: "https://example.com/" }, { id: 4 });
  await s.onClicked({ menuItemId: menuFor("link", false).id, linkUrl: "https://example.com/b.zip" }, { id: 4 });
  assert.deepEqual(s.sent.map((m) => [m.type, m.url, m.private]),
    [["catch", "https://example.com/a.zip", true], ["catch", "https://example.com/b.zip", false]]);
  assert.match(menuFor("link", true).title, /privately/);
});

test("private menu sends private:true (page)", async () => {
  const s = menuSetup({ ok: true, accepted: true });
  await s.onClicked({ menuItemId: menuFor("page", true).id, pageUrl: "https://example.com/" }, { id: 4 });
  await s.onClicked({ menuItemId: menuFor("page", false).id, pageUrl: "https://example.com/" }, { id: 4 });
  assert.deepEqual(s.grabs, [[4, { clicked: null, isPrivate: true }], [4, { clicked: null, isPrivate: false }]]);
});

test("private menu: Goatload refuses → never the browser, Chris is told instead", async () => {
  const s = menuSetup({ ok: true, accepted: false });
  await s.onClicked({ menuItemId: menuFor("image", true).id, srcUrl: "https://example.com/p.png" }, { id: 4 });
  assert.deepEqual(s.downloads, []);
  assert.deepEqual(s.told, [4]);
});

test("private menu: no answer from Goatload → never the browser, Chris is told instead", async () => {
  const s = menuSetup(null);
  await s.onClicked({ menuItemId: menuFor("link", true).id, linkUrl: "https://example.com/a.zip" }, { id: 7 });
  assert.deepEqual(s.downloads, []);
  assert.deepEqual(s.told, [7]);
});

test("private video menu: Goatload doesn't take it → Chris is told", async () => {
  const s = menuSetup(null, false);
  await s.onClicked({ menuItemId: menuFor("page", true).id, pageUrl: "https://example.com/" }, { id: 4 });
  assert.deepEqual(s.told, [4]);
});

test("public menu: Goatload refuses → the browser downloads it", async () => {
  const s = menuSetup({ ok: true, accepted: false });
  await s.onClicked({ menuItemId: menuFor("image", false).id, srcUrl: "https://example.com/p.png" }, { id: 4 });
  assert.deepEqual(s.downloads, ["https://example.com/p.png"]);
  assert.deepEqual(s.told, []);
});

test("Firefox: size unknown at onCreated is looked up after the pause; a small file goes back to the browser", async () => {
  const refreshed = [];
  const s = setup({ ok: true, accepted: true });
  s.deps.downloads.refresh = async (id) => { refreshed.push(id); return big({ totalBytes: 1000, fileSize: 1000 }); };
  await createCatcher(s.deps)(big({ totalBytes: -1, fileSize: -1 }));
  assert.deepEqual(refreshed, [7]);
  assert.deepEqual(names(s.calls), ["pause", "resume"]);
  assert.equal(s.sent.length, 0);
});

test("Firefox: a looked-up size over the minimum is caught and sent with that size", async () => {
  const s = setup({ ok: true, accepted: true });
  s.deps.downloads.refresh = async () => big({ totalBytes: 3_000_000, fileSize: 3_000_000 });
  await createCatcher(s.deps)(big({ totalBytes: -1, fileSize: -1 }));
  assert.deepEqual(names(s.calls), ["pause", "cancel", "erase"]);
  assert.equal(s.sent[0].fileSize, 3_000_000);
});

test("a known size or no refresh (Chromium) never looks the size up again", async () => {
  const s = setup({ ok: true, accepted: true });
  let refreshed = 0;
  s.deps.downloads.refresh = async () => { refreshed++; return null; };
  await createCatcher(s.deps)(big());
  assert.equal(refreshed, 0);
  const c = setup({ ok: true, accepted: true });
  await c.onCreated(big({ totalBytes: -1, fileSize: -1 }));
  assert.deepEqual(names(c.calls), ["pause", "cancel", "erase"]);
  assert.equal(c.sent[0].fileSize, null);
});

// --- Chromium: the browser's own "What do you want to do with ...?" (its setting "ask before downloading") ---

function holdSetup(reply, o = {}) {
  const s = setup(reply, { holdsName: true, ...o });
  s.deps.downloads.isRunning = o.isRunning ?? (async () => true);
  const { onCreated, onDeterminingFilename: onName } = createNameHolder(createCatcher(s.deps));
  const named = (item) => { // what the browser does: it asks its question once the name is let go
    const before = s.calls.length;
    const holding = onName(item, (...a) => s.calls.push(["name", ...a]));
    if (!holding) s.calls.splice(before, 0, ["name"]);
    return holding;
  };
  return { ...s, onCreated, named };
}
const tick = (ms = 0) => new Promise((r) => setTimeout(r, ms));

test("browser asks for each download: the name is held until Goatload took the file, so no question appears", async () => {
  let answer;
  const s = holdSetup(() => new Promise((r) => { answer = r; }), { timeoutMs: 2000 });
  const done = s.onCreated(big());
  assert.equal(s.named(big()), true);
  await tick(5);
  assert.deepEqual(names(s.calls), ["pause"]);
  answer({ ok: true, accepted: true });
  await done; await tick();
  assert.deepEqual(names(s.calls), ["pause", "cancel", "erase", "name"]);
});

test("browser asks for each download: one Goatload doesn't take is named by the browser, with its pop-up back on first", async () => {
  for (const reply of [{ ok: true, accepted: false }, { ok: false, error: "app-unreachable" }, () => Promise.reject(new Error("host not found")), () => new Promise(() => {})]) {
    const s = holdSetup(reply);
    const done = s.onCreated(big());
    s.named(big());
    await done; await tick();
    assert.deepEqual(s.calls.filter((c) => c[0] !== "ui").map((c) => c.length), [2, 2, 1]); // no name of our own suggested
    assert.deepEqual(names(s.calls), ["pause", "resume", "name"]);
    assert.deepEqual(ui(s.calls), [true]);
    assert.ok(s.calls.findIndex((c) => c[0] === "ui") < s.calls.findIndex((c) => c[0] === "name"));
  }
});

test("browser asks for each download: one the rules leave alone still gets its question", async () => {
  for (const item of [big({ totalBytes: 1000, fileSize: 1000 }), big({ url: "blob:https://x.test/1", finalUrl: "" }), big({ url: "data:,x", finalUrl: "" })]) {
    const s = holdSetup({ ok: true, accepted: true });
    const done = s.onCreated(item);
    s.named(item);
    await done; await tick();
    assert.deepEqual(names(s.calls), ["name"]);
    assert.deepEqual(ui(s.calls), [true]);
    assert.equal(s.sent.length, 0);
  }
});

test("a name is only held for a download being decided: a resumed or finished decision lets it go at once", async () => {
  const s = holdSetup({ ok: true, accepted: false });
  assert.equal(s.named(big({ id: 99 })), false);
  await s.onCreated(big());
  assert.equal(s.named(big()), false);
  assert.equal(s.sent.length, 1);
});

test("several at once: each name waits for its own answer", async () => {
  const answers = {};
  const s = holdSetup((msg) => new Promise((r) => { answers[msg.url] = r; }), { timeoutMs: 2000 });
  const all = [1, 2, 3].map((id) => big({ id, url: `https://x.test/${id}.zip` }));
  const done = all.map((i) => s.onCreated(i));
  all.forEach((i) => s.named(i));
  await tick(5);
  answers["https://x.test/2.zip"]({ ok: true, accepted: true });
  await done[1]; await tick();
  assert.equal(names(s.calls).filter((n) => n === "name").length, 1);
  assert.deepEqual(s.calls.filter((c) => c[0] === "cancel"), [["cancel", 2]]);
  answers["https://x.test/1.zip"]({ ok: true, accepted: false });
  answers["https://x.test/3.zip"]({ ok: true, accepted: true });
  await Promise.all(done); await tick();
  assert.equal(names(s.calls).filter((n) => n === "name").length, 3);
});

test("Goatload says yes after the wait: the browser's copy and its question go away", async () => {
  const s = holdSetup(() => tick(60).then(() => ({ ok: true, accepted: true, rules: { minBytes: 9, excludedExts: [] } })));
  await s.onCreated(big());
  assert.deepEqual(names(s.calls), ["pause", "resume"]);
  await tick(100);
  assert.deepEqual(names(s.calls), ["pause", "resume", "cancel", "erase"]);
  assert.equal(s.rules().minBytes, 9);
});

test("a late no, or a late yes for a file the browser already finished, changes nothing", async () => {
  const no = holdSetup(() => tick(60).then(() => ({ ok: true, accepted: false })));
  const finished = holdSetup(() => tick(60).then(() => ({ ok: true, accepted: true })), { isRunning: async () => false });
  for (const s of [no, finished]) {
    await s.onCreated(big());
    await tick(100);
    assert.deepEqual(names(s.calls), ["pause", "resume"]);
  }
});

test("Firefox: no name to hold, so a late yes and the pop-up stay as they were", async () => {
  const s = setup(() => tick(60).then(() => ({ ok: true, accepted: true })));
  await s.onCreated(big());
  await tick(100);
  assert.deepEqual(names(s.calls), ["pause", "resume"]);
  const small = setup({ ok: true, accepted: true });
  await small.onCreated(big({ totalBytes: 1000, fileSize: 1000 }));
  assert.deepEqual(small.calls, []);
});
