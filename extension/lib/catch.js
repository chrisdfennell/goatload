import { shouldCatch, knownSize } from "./rules.js";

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
  const quiet = async (fn) => { try { await fn(); } catch { /* the item may already be gone */ } };

  return async function onCreated(item) {
    if (item.state !== "in_progress") return;
    const url = item.finalUrl || item.url;
    if (!WEB.has(scheme(item.url)) || !WEB.has(scheme(url))) return;
    if (bypass.consume(item.url) || (item.finalUrl && bypass.consume(item.finalUrl))) return;
    if (!shouldCatch(item, await getRules())) return;

    await quiet(() => downloads.pause(item.id));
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
