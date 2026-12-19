import { test } from "node:test";
import assert from "node:assert/strict";
import { classify, sizeFrom } from "../lib/sniff.js";

const cases = [
  ["https://cdn.media.test/v/master.m3u8", "", "hls"],
  ["https://cdn.media.test/v/master.M3U8?token=abc", null, "hls"],
  ["https://cdn.media.test/v/playlist", "application/vnd.apple.mpegurl", "hls"],
  ["https://cdn.media.test/v/playlist", "application/x-mpegURL; charset=utf-8", "hls"],
  ["https://cdn.media.test/v/manifest.mpd?x=1", "", "dash"],
  ["https://cdn.media.test/v/manifest", "application/dash+xml", "dash"],
  ["https://cdn.media.test/v/clip.mp4", "video/mp4", "file"],
  ["https://cdn.media.test/v/clip", "video/webm", "file"],
  ["https://cdn.media.test/v/seg1.ts", "video/mp2t", null],
  ["https://cdn.media.test/v/seg1.ts?x=.m3u8", "application/octet-stream", null],
  ["https://cdn.media.test/v/seg", "video/mp2t", null],
  ["https://cdn.media.test/v/chunk-3.m4s", "video/mp4", null],
  ["https://cdn.media.test/v/page.html", "text/html", null],
  ["https://cdn.media.test/v/a.m3u8.html", "text/html", null],
  ["blob:https://media.test/1234", "video/mp4", null],
  ["data:video/mp4;base64,AAAA", "video/mp4", null],
  ["not a url", "video/mp4", null],
];

for (const [url, type, want] of cases) {
  test(`classify ${url} (${type}) -> ${want}`, () => assert.equal(classify(url, type), want));
}

test("sizeFrom prefers Content-Range total", () => {
  assert.equal(sizeFrom([{ name: "Content-Length", value: "100" }, { name: "content-range", value: "bytes 0-99/123456" }]), 123456);
});

test("sizeFrom falls back to Content-Length", () => {
  assert.equal(sizeFrom([{ name: "content-length", value: "4096" }]), 4096);
});

test("sizeFrom unknown total or nothing -> null", () => {
  assert.equal(sizeFrom([{ name: "Content-Range", value: "bytes 0-99/*" }]), null);
  assert.equal(sizeFrom([]), null);
  assert.equal(sizeFrom(undefined), null);
  assert.equal(sizeFrom([{ name: "Content-Length", value: "abc" }]), null);
});
