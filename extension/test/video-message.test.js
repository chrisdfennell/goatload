import { test } from "node:test";
import assert from "node:assert/strict";
import { buildVideoMessage, cookieUrls } from "../lib/video-message.js";

const cookie = (domain, name, path = "/", value = "v") => ({
  domain, hostOnly: !domain.startsWith("."), path, secure: true, expirationDate: 1893456000.5, name, value,
  session: false, storeId: "0", httpOnly: true, sameSite: "lax",
});

const base = () => ({
  pageUrl: "https://media.test/watch/1",
  title: "A clip",
  streams: [
    { url: "https://cdn.media.test/master.m3u8", kind: "hls", size: null },
    { url: "https://cdn.media.test/a.mp4", kind: "file", size: 99 },
  ],
  cookies: [cookie(".media.test", "sid")],
  userAgent: "UA/1",
  window: { left: 1, top: 2, width: 800, height: 600, id: 9, focused: true },
});

test("exact keys", () => {
  const m = buildVideoMessage(base());
  assert.deepEqual(Object.keys(m).sort(), ["cookies", "pageUrl", "private", "streams", "title", "type", "userAgent", "window"]);
  assert.equal(m.type, "video");
  assert.deepEqual(m.window, { left: 1, top: 2, width: 800, height: 600 });
  assert.deepEqual(Object.keys(m.cookies[0]).sort(), ["domain", "expirationDate", "hostOnly", "name", "path", "secure", "value"]);
  assert.deepEqual(Object.keys(m.streams[0]).sort(), ["kind", "size", "url"]);
});

test("clicked stream first and marked, the rest as stored", () => {
  const m = buildVideoMessage({ ...base(), clicked: "https://cdn.media.test/a.mp4" });
  assert.deepEqual(m.streams.map((s) => s.url), ["https://cdn.media.test/a.mp4", "https://cdn.media.test/master.m3u8"]);
  assert.equal(m.streams[0].clicked, true);
  assert.equal("clicked" in m.streams[1], false);
  assert.equal(buildVideoMessage(base()).streams.some((s) => "clicked" in s), false);
  assert.deepEqual(buildVideoMessage(base()).streams.map((s) => s.url), ["https://cdn.media.test/master.m3u8", "https://cdn.media.test/a.mp4"]);
});

test("an extra clicked stream not in the list is added first", () => {
  const m = buildVideoMessage({ ...base(), clicked: { url: "https://cdn.media.test/b.webm", kind: "file", size: null } });
  assert.equal(m.streams[0].url, "https://cdn.media.test/b.webm");
  assert.equal(m.streams.length, 3);
});

test("cookies deduped by domain+name+path", () => {
  const m = buildVideoMessage({ ...base(), cookies: [cookie(".media.test", "sid", "/", "a"), cookie(".media.test", "sid", "/", "b"), cookie(".media.test", "sid", "/v"), cookie("cdn.media.test", "sid")] });
  assert.equal(m.cookies.length, 3);
  assert.equal(m.cookies[0].value, "a");
});

test("private defaults false", () => {
  assert.equal(buildVideoMessage(base()).private, false);
  assert.equal(buildVideoMessage({ ...base(), private: true }).private, true);
  assert.equal(buildVideoMessage({ ...base(), window: null, title: "" }).window, null);
});

test("cookieUrls: page plus each stream origin, once", () => {
  assert.deepEqual(cookieUrls("https://media.test/watch/1", base().streams), ["https://media.test/watch/1", "https://cdn.media.test/"]);
});

// A page whose player plays a blob: (MSE) stream, like YouTube: the page itself is the video, for yt-dlp.
test("a page entry becomes the pageUrl and is never sent as a stream", () => {
  const m = buildVideoMessage({
    ...base(),
    pageUrl: "https://media.test/feed",
    streams: [{ url: "https://player.media.test/embed/7", kind: "page", size: null }, ...base().streams],
    clicked: "https://player.media.test/embed/7",
  });
  assert.equal(m.pageUrl, "https://player.media.test/embed/7");
  assert.ok(m.streams.every((s) => s.kind !== "page"));
  assert.ok(m.streams.every((s) => !s.clicked));
  assert.equal(m.streams.length, 2);
});

test("page entries are dropped when nothing is clicked", () => {
  const m = buildVideoMessage({ ...base(), streams: [{ url: "https://media.test/watch/1", kind: "page", size: null }] });
  assert.equal(m.pageUrl, "https://media.test/watch/1");
  assert.deepEqual(m.streams, []);
});
