// Which downloads Goatload takes over. Rules come from the app (Settings) with each reply.
export const DEFAULT_RULES = Object.freeze({ minBytes: 1048576, excludedExts: [] });

const DOUBLE = ["tar.gz", "tar.bz2", "tar.xz", "tar.zst"];

function basename(path) {
  return (path || "").split(/[\\/]/).pop() || "";
}

function urlPath(url) {
  try { return decodeURIComponent(new URL(url).pathname); } catch { return ""; }
}

/** Extensions of a file name, lower-case: the ".tar.gz"-style double one first when present, then the last one. */
export function extensionsOf(name) {
  const n = basename(name).toLowerCase();
  const out = [];
  for (const d of DOUBLE) if (n.endsWith("." + d) && n.length > d.length + 1) out.push(d);
  const dot = n.lastIndexOf(".");
  if (dot > 0 && dot < n.length - 1) out.push(n.slice(dot + 1));
  return out;
}

export function knownSize(item) {
  if (item.totalBytes > 0) return item.totalBytes;
  if (item.fileSize > 0) return item.fileSize;
  return null;
}

export function shouldCatch(item, rules) {
  const r = rules && typeof rules.minBytes === "number" ? rules : DEFAULT_RULES;
  const size = knownSize(item);
  if (size !== null && size < r.minBytes) return false;
  const exts = basename(item.filename) ? extensionsOf(item.filename) : extensionsOf(urlPath(item.finalUrl || item.url));
  const excluded = (r.excludedExts || []).map((e) => String(e).toLowerCase().replace(/^\./, ""));
  if (exts.some((e) => excluded.includes(e))) return false;
  return true;
}
