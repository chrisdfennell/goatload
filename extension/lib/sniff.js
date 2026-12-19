// Decides which network responses are video worth offering: whole streams, never their segments.
const HLS_TYPES = ["application/vnd.apple.mpegurl", "application/x-mpegurl"];

export function classify(url, contentType) {
  let path;
  try {
    const u = new URL(url);
    if (u.protocol !== "http:" && u.protocol !== "https:") return null;
    path = u.pathname.toLowerCase();
  } catch {
    return null;
  }
  const type = (contentType || "").split(";")[0].trim().toLowerCase();
  if (type === "video/mp2t" || path.endsWith(".ts") || path.endsWith(".m4s")) return null;
  if (path.endsWith(".m3u8") || HLS_TYPES.includes(type)) return "hls";
  if (path.endsWith(".mpd") || type === "application/dash+xml") return "dash";
  if (type.startsWith("video/")) return "file";
  return null;
}

// webRequest responseHeaders: [{name, value}]. Content-Range's total beats Content-Length (a 206 is one slice).
export function sizeFrom(headers) {
  const get = (n) => (headers || []).find((h) => h.name.toLowerCase() === n)?.value;
  const total = /\/(\d+)\s*$/.exec(get("content-range") || "");
  if (total) return Number(total[1]);
  const len = get("content-length");
  return len && /^\d+$/.test(len.trim()) ? Number(len) : null;
}
