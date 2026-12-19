// Streams seen per tab, kept in storage.session so they outlive the MV3 service worker being stopped.
const MAX_PER_TAB = 20;

const bare = (url) => {
  try {
    const u = new URL(url);
    return u.origin + u.pathname;
  } catch {
    return url;
  }
};

export function createTabStore(storage = chrome.storage.session) {
  let queue = Promise.resolve();
  // Read-modify-write one at a time: many responses arrive together.
  const serial = (fn) => (queue = queue.then(fn, fn));
  const key = (tabId) => `tab:${tabId}`;
  const read = async (tabId) => (await storage.get(key(tabId)))[key(tabId)] ?? [];

  return {
    add: (tabId, { url, kind, size }) => serial(async () => {
      const list = await read(tabId);
      const same = list.find((s) => bare(s.url) === bare(url));
      if (same) {
        // Keep its place: the first playlist a page asks for is usually the master.
        same.url = url;
        const larger = Math.max(same.size ?? -1, size ?? -1);
        same.size = larger >= 0 ? larger : null;
      } else {
        list.push({ url, kind, size: size ?? null });
        if (list.length > MAX_PER_TAB) {
          // Make room from the oldest direct file (ads, previews); playlists seen first stay, as the master is
          // usually the first one. With no file to drop, the newcomer is the one left out.
          const file = list.findIndex((s) => s.kind === "file");
          list.splice(file >= 0 ? file : list.length - 1, 1);
        }
      }
      await storage.set({ [key(tabId)]: list });
      return list.length;
    }),
    list: (tabId) => serial(() => read(tabId)),
    clear: (tabId) => serial(() => storage.remove(key(tabId))),
  };
}
