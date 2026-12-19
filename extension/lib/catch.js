import { shouldCatch, knownSize } from "./rules.js";
import { classify } from "./sniff.js";

const WEB = new Set(["http:", "https:", "ftp:"]);

function scheme(url) {
  try { return new URL(url).protocol; } catch { return ""; }
}

/** The exact message the native host forwards to Goatload. */
export function buildCatchMessage(item, { cookies, userAgent, window, private: isPrivate }) {
  return {
    type: "catch",
    url: item.url,
    finalUrl: item.finalUrl || null,
    referrer: item.referrer || null,
    filename: (item.filename || "").split(/[\\/]/).pop() || "",
    fileSize: knownSize(item),
    mime: item.mime || null,
    cookies: cookies || null,
    userAgent,
    window: window ? { left: window.left, top: window.top, width: window.width, height: window.height } : null,
    private: !!isPrivate,
  };
}

const quiet = async (fn) => { try { await fn(); } catch { /* the item may already be gone */ } };

function withTimeout(promise, ms) {
  let timer;
  return Promise.race([promise, new Promise((resolve) => { timer = setTimeout(() => resolve(null), ms); })])
    .finally(() => clearTimeout(timer));
}

/**
 * Handles downloads.onCreated. Never loses a download: anything other than a clear "accepted"
 * from Goatload within timeoutMs lets the browser carry on.
 */
export function createCatcher(deps) {
  const { downloads, sendNative, getCookies, getWindow, getRules, setRules, bypass, userAgent, timeoutMs = 3000 } = deps;
  return async function onCreated(item) {
    if (item.state !== "in_progress") return;
    const url = item.finalUrl || item.url;
    if (!WEB.has(scheme(item.url)) || !WEB.has(scheme(url))) return;
    if (bypass.consume(item.url) || (item.finalUrl && bypass.consume(item.finalUrl))) return;
    const rules = await getRules();
    if (!shouldCatch(item, rules)) return;

    await quiet(() => downloads.pause(item.id));
    if (downloads.refresh && knownSize(item) === null) {
      // Firefox learns the size only after onCreated: look again before the size rule is skipped for good.
      const fresh = await downloads.refresh(item.id).catch(() => null);
      if (fresh) item = { ...item, totalBytes: fresh.totalBytes, fileSize: fresh.fileSize };
      if (!shouldCatch(item, rules)) {
        await quiet(() => downloads.resume(item.id));
        return;
      }
    }
    let reply = null;
    try {
      reply = await withTimeout((async () => {
        const [cookies, window] = await Promise.all([getCookies(url), getWindow()]);
        return sendNative(buildCatchMessage(item, { cookies, userAgent, window, private: false }));
      })(), timeoutMs);
    } catch {
      reply = null;
    }

    // The browser decides on its pop-up before onCreated fires, so it's switched for the next download:
    // off while Goatload answers, back on when it doesn't (the browser then keeps showing its own downloads).
    if (downloads.setUi) await quiet(() => downloads.setUi(reply?.ok === true ? false : true));

    if (reply && reply.accepted === true) {
      await quiet(() => downloads.cancel(item.id));
      await quiet(() => downloads.erase({ id: item.id }));
      if (reply.rules) await quiet(() => setRules(reply.rules));
    } else {
      await quiet(() => downloads.resume(item.id));
    }
  };
}

/** The context menu: link and image hand over a file, video and page the tab's video; each also privately. */
export const MENUS = [
  { id: "goatload-download", title: "Download with Goatload", contexts: ["link", "image"], video: false, private: false },
  { id: "goatload-video", title: "Download with Goatload", contexts: ["video", "page"], video: true, private: false },
  { id: "goatload-download-private", title: "Download privately with Goatload", contexts: ["link", "image"], video: false, private: true },
  { id: "goatload-video-private", title: "Download privately with Goatload", contexts: ["video", "page"], video: true, private: true },
];

/**
 * Handles contextMenus.onClicked. A public file Goatload doesn't accept goes to the browser, so it's never lost.
 * A private one never does (it would land in the browser's downloads): Chris is told to start Goatload instead.
 */
export function createMenuClick({ sendNative, getCookies, getWindow, setRules, bypass, download, grabVideo, tellNotRunning, userAgent }) {
  return async function onClicked(info, tab) {
    const menu = MENUS.find((m) => m.id === info.menuItemId);
    if (!menu) return;
    const tell = () => quiet(() => tellNotRunning(tab?.id));
    if (menu.video) {
      if (!(tab?.id >= 0)) return;
      const src = info.mediaType === "video" && /^https?:/i.test(info.srcUrl || "") ? info.srcUrl : null;
      const taken = await grabVideo(tab.id, { clicked: src && { url: src, kind: classify(src, "") ?? "file", size: null }, isPrivate: menu.private });
      if (!taken && menu.private) await tell();
      return;
    }
    const url = info.linkUrl || info.srcUrl;
    if (!url) return;
    const item = { url, finalUrl: null, referrer: info.pageUrl || null, filename: "", totalBytes: 0, fileSize: -1, mime: null };
    let reply = null;
    try {
      const [cookies, window] = await Promise.all([getCookies(url), getWindow()]);
      reply = await sendNative(buildCatchMessage(item, { cookies, userAgent, window, private: menu.private }));
    } catch { reply = null; }
    if (reply?.accepted === true) {
      if (reply.rules) await setRules(reply.rules);
      return;
    }
    if (menu.private) {
      await tell();
      return;
    }
    // Goatload didn't take it: never lose the download, let the browser have it (and not catch it again).
    bypass.add(url);
    await quiet(() => download(url));
  };
}
