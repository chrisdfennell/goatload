// The "video" message Goatload's app parses (Messages.TryParseVideo): exactly these keys.

const pickCookie = (c) => ({
  domain: c.domain, hostOnly: !!c.hostOnly, path: c.path, secure: !!c.secure,
  expirationDate: c.expirationDate ?? null, name: c.name, value: c.value,
});

const pickStream = (s) => ({ url: s.url, kind: s.kind, size: s.size ?? null });

/**
 * clicked: the URL of a stored stream to put first, or a stream object (e.g. a right-clicked
 * <video>'s src) that goes first even if it wasn't sniffed.
 */
export function buildVideoMessage({ pageUrl, title, streams = [], cookies = [], userAgent, window, private: isPrivate, clicked }) {
  let first = typeof clicked === "string" ? streams.find((s) => s.url === clicked) : clicked;
  // A "page" entry is a blob: (MSE) player's page, e.g. YouTube: that page is what yt-dlp opens, never a stream.
  if (first?.kind === "page") {
    pageUrl = first.url;
    first = null;
  }
  const real = streams.filter((s) => s.kind !== "page");
  const ordered = first ? [first, ...real.filter((s) => s.url !== first.url)] : real;
  const seen = new Set();
  const unique = cookies.filter((c) => {
    const k = `${c.domain}\n${c.name}\n${c.path}`;
    return seen.has(k) ? false : seen.add(k);
  });
  return {
    type: "video",
    pageUrl,
    title: title || null,
    // The one Chris picked is the fallback Goatload uses, whatever its kind.
    streams: ordered.map((s, i) => (first && i === 0 ? { ...pickStream(s), clicked: true } : pickStream(s))),
    cookies: unique.map(pickCookie),
    userAgent,
    window: window ? { left: window.left, top: window.top, width: window.width, height: window.height } : null,
    private: !!isPrivate,
  };
}

// Where to read cookies from: the page, plus each stream's origin (CDNs often set their own).
export function cookieUrls(pageUrl, streams) {
  const urls = [pageUrl];
  for (const s of streams) {
    try {
      const origin = new URL(s.url).origin + "/";
      if (!urls.some((u) => u.startsWith(origin))) urls.push(origin);
    } catch { /* not a URL: no cookies for it */ }
  }
  return urls;
}
