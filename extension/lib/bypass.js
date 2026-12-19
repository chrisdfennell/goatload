// URLs the user Alt+clicked: the browser keeps those downloads, once, within 10 s.
const TTL_MS = 10_000;

export function createBypass(now = Date.now) {
  const entries = new Map();
  return {
    add(url) {
      entries.set(url, now());
    },
    consume(url) {
      if (!url || !entries.has(url)) return false;
      const at = entries.get(url);
      entries.delete(url);
      return now() - at <= TTL_MS;
    },
  };
}
