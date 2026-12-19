import { test } from "node:test";
import assert from "node:assert/strict";
import { createTabStore } from "../lib/tabstore.js";

// Same surface as chrome.storage.session: get(key) -> {key: value}, set(obj), remove(key).
function fakeStorage() {
  const data = {};
  return {
    data,
    async get(key) { return key in data ? { [key]: structuredClone(data[key]) } : {}; },
    async set(obj) { for (const [k, v] of Object.entries(obj)) data[k] = structuredClone(v); },
    async remove(key) { delete data[key]; },
  };
}

test("dedupes ignoring query: keeps newest full URL and larger size, in place", async () => {
  const s = createTabStore(fakeStorage());
  await s.add(1, { url: "https://cdn.media.test/master.m3u8?t=1", kind: "hls", size: null });
  await s.add(1, { url: "https://cdn.media.test/v720.m3u8", kind: "hls", size: null });
  await s.add(1, { url: "https://cdn.media.test/master.m3u8?t=2", kind: "hls", size: 10 });
  await s.add(1, { url: "https://cdn.media.test/master.m3u8?t=3", kind: "hls", size: 5 });
  const list = await s.list(1);
  assert.equal(list.length, 2);
  assert.deepEqual(list[0], { url: "https://cdn.media.test/master.m3u8?t=3", kind: "hls", size: 10 });
  assert.equal(list[1].url, "https://cdn.media.test/v720.m3u8");
});

test("caps at 20: playlists seen first stay (the master comes first)", async () => {
  const s = createTabStore(fakeStorage());
  for (let i = 0; i < 25; i++) await s.add(7, { url: `https://cdn.media.test/${i}.m3u8`, kind: "hls", size: null });
  const list = await s.list(7);
  assert.equal(list.length, 20);
  assert.equal(list[0].url, "https://cdn.media.test/0.m3u8");
  assert.equal(list[19].url, "https://cdn.media.test/19.m3u8");
});

test("caps at 20: many ad files never push out the master playlist", async () => {
  const s = createTabStore(fakeStorage());
  await s.add(8, { url: "https://cdn.media.test/master.m3u8", kind: "hls", size: null });
  for (let i = 0; i < 40; i++) await s.add(8, { url: `https://ads.test/${i}.mp4`, kind: "file", size: 10 });
  const list = await s.list(8);
  assert.equal(list.length, 20);
  assert.equal(list[0].url, "https://cdn.media.test/master.m3u8");
  assert.equal(list[19].url, "https://ads.test/39.mp4"); // the oldest files make room
});

test("add returns the count", async () => {
  const s = createTabStore(fakeStorage());
  assert.equal(await s.add(1, { url: "https://a.test/a.mp4", kind: "file", size: 1 }), 1);
  assert.equal(await s.add(1, { url: "https://a.test/a.mp4?r=2", kind: "file", size: 1 }), 1);
});

test("parallel adds are not lost", async () => {
  const s = createTabStore(fakeStorage());
  await Promise.all(Array.from({ length: 10 }, (_, i) => s.add(3, { url: `https://a.test/${i}.mpd`, kind: "dash", size: null })));
  assert.equal((await s.list(3)).length, 10);
});

test("survives a new store instance on the same storage", async () => {
  const storage = fakeStorage();
  await createTabStore(storage).add(2, { url: "https://cdn.media.test/m.m3u8", kind: "hls", size: null });
  assert.equal(storage.data["tab:2"].length, 1);
  const list = await createTabStore(storage).list(2);
  assert.equal(list[0].url, "https://cdn.media.test/m.m3u8");
});

test("clear removes, tabs are separate", async () => {
  const s = createTabStore(fakeStorage());
  await s.add(1, { url: "https://a.test/1.m3u8", kind: "hls", size: null });
  await s.add(2, { url: "https://a.test/2.m3u8", kind: "hls", size: null });
  await s.clear(1);
  assert.deepEqual(await s.list(1), []);
  assert.equal((await s.list(2)).length, 1);
});
