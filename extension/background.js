import { createCatcher, createNameHolder, createMenuClick, MENUS } from "./lib/catch.js";
import { createBypass } from "./lib/bypass.js";
import { resumeOrRestart } from "./lib/resume.js";
import { DEFAULT_RULES } from "./lib/rules.js";
import { classify, sizeFrom } from "./lib/sniff.js";
import { createTabStore } from "./lib/tabstore.js";
import { buildVideoMessage, cookieUrls } from "./lib/video-message.js";

const HOST = "com.goatload.host";
const bypass = createBypass();

const getRules = async () => (await chrome.storage.local.get("rules")).rules ?? DEFAULT_RULES;
const setRules = (rules) => chrome.storage.local.set({ rules });
const sendNative = (msg) => chrome.runtime.sendNativeMessage(HOST, msg);

async function getCookies(url) {
  try {
    const list = await chrome.cookies.getAll({ url });
    return list.map((c) => `${c.name}=${c.value}`).join("; ") || null;
  } catch {
    return null;
  }
}

async function getWindow() {
  try { return await chrome.windows.getLastFocused(); } catch { return null; }
}

const deps = {
  downloads: {
    pause: (id) => chrome.downloads.pause(id),
    // runtime.getBrowserInfo exists only in Firefox, whose pause/resume can fail where Chromium's can't (lib/resume.js).
    resume: chrome.runtime.getBrowserInfo ? resumeOrRestart(chrome.downloads, bypass) : (id) => chrome.downloads.resume(id),
    ...(chrome.runtime.getBrowserInfo && { refresh: async (id) => (await chrome.downloads.search({ id }))[0] }),
    cancel: (id) => chrome.downloads.cancel(id),
    erase: (query) => chrome.downloads.erase(query),
    isRunning: async (id) => (await chrome.downloads.search({ id }))[0]?.state === "in_progress",
    setUi: (enabled) => chrome.downloads.setUiOptions?.({ enabled }),
  },
  sendNative, getCookies, getWindow, getRules, setRules, bypass,
  userAgent: navigator.userAgent,
};

if (chrome.downloads.onDeterminingFilename) {
  // The browser waits 15 s for a name before it goes on without one: answer well before that.
  const holder = createNameHolder(createCatcher({ ...deps, holdsName: true, timeoutMs: 10_000 }));
  chrome.downloads.onCreated.addListener(holder.onCreated);
  chrome.downloads.onDeterminingFilename.addListener(holder.onDeterminingFilename);
} else {
  chrome.downloads.onCreated.addListener(createCatcher(deps)); // Firefox
}

// --- Video: streams seen per tab ---
const streams = createTabStore();

async function noteStream(tabId, stream) {
  const count = await streams.add(tabId, stream);
  chrome.action.setBadgeText({ tabId, text: String(count) }).catch(() => {});
  chrome.action.setBadgeBackgroundColor({ tabId, color: "#9B3328" }).catch(() => {});
}

chrome.webRequest.onHeadersReceived.addListener((d) => {
  if (d.tabId < 0) return;
  // A new page in the tab: forget the old page's streams first (the page itself may be a stream).
  const ready = d.type === "main_frame" ? streams.clear(d.tabId) : Promise.resolve();
  const type = (d.responseHeaders || []).find((h) => h.name.toLowerCase() === "content-type")?.value;
  const kind = classify(d.url, type);
  ready.then(() => kind && noteStream(d.tabId, { url: d.url, kind, size: kind === "file" ? sizeFrom(d.responseHeaders) : null }));
}, { urls: ["<all_urls>"] }, ["responseHeaders"]);

chrome.tabs.onRemoved.addListener((tabId) => streams.clear(tabId));

async function allCookies(urls) {
  const lists = await Promise.all(urls.map((url) => chrome.cookies.getAll({ url }).catch(() => [])));
  return lists.flat();
}

/** Sends the tab's video to Goatload. clicked: a stored stream URL or an extra stream object to put first. */
async function grabVideo(tabId, { clicked = null, isPrivate = false } = {}) {
  const tab = await chrome.tabs.get(tabId);
  if (!/^https?:/i.test(tab.url || "")) return false;
  const list = await streams.list(tabId);
  const all = clicked && typeof clicked === "object" ? [clicked, ...list] : list;
  const [cookies, window] = await Promise.all([allCookies(cookieUrls(tab.url, all)), getWindow()]);
  try {
    const reply = await sendNative(buildVideoMessage({
      pageUrl: tab.url, title: tab.title, streams: list, cookies, userAgent: navigator.userAgent, window, private: isPrivate, clicked,
    }));
    return reply?.accepted === true;
  } catch {
    return false; // Goatload not installed or not running
  }
}

chrome.runtime.onMessage.addListener((msg, sender, sendResponse) => {
  if (sender.id !== chrome.runtime.id) return;
  if (msg?.type === "bypass" && typeof msg.url === "string") bypass.add(msg.url);
  if (msg?.type === "sawVideo" && typeof msg.url === "string" && sender.tab?.id >= 0) {
    // A <video src> that is itself a playlist counts as that kind; anything else is a direct file.
    noteStream(sender.tab.id, { url: msg.url, kind: classify(msg.url, "") ?? "file", size: null });
  }
  if (msg?.type === "sawPlayer" && sender.tab?.id >= 0 && /^https?:/i.test(sender.url || "")) {
    // The frame's own URL: for an embedded player that's the embed page yt-dlp knows.
    noteStream(sender.tab.id, { url: sender.url, kind: "page", size: null });
  }
  if (msg?.type === "grabVideo" && sender.tab?.id >= 0) {
    // The button over a playing video: that video's src goes first when it's a real URL.
    const src = typeof msg.src === "string" && /^https?:/i.test(msg.src) ? msg.src : null;
    grabVideo(sender.tab.id, { clicked: src && { url: src, kind: classify(src, "") ?? "file", size: null } }).then(sendResponse);
    return true;
  }
  if (msg?.type === "popupList" && Number.isInteger(msg.tabId)) {
    streams.list(msg.tabId).then(sendResponse);
    return true;
  }
  if (msg?.type === "popupGrab" && Number.isInteger(msg.tabId)) {
    grabVideo(msg.tabId, { clicked: typeof msg.url === "string" ? msg.url : null }).then(sendResponse);
    return true;
  }
});

async function hello() {
  try {
    const reply = await sendNative({ type: "hello" });
    if (reply?.rules) await setRules(reply.rules);
    if (reply?.ok === true) await deps.downloads.setUi(false);
  } catch { /* Goatload not installed or not registered: rules stay as they were */ }
}

chrome.runtime.onInstalled.addListener(() => {
  for (const { id, title, contexts } of MENUS) chrome.contextMenus.create({ id, title, contexts });
  hello();
});
chrome.runtime.onStartup.addListener(hello);

/** A private download Goatload didn't take: a red "!" on the button, the tooltip says what to do. Names nothing. */
async function tellNotRunning(tabId) {
  const where = tabId >= 0 ? { tabId } : {};
  await chrome.action.setBadgeText({ ...where, text: "!" });
  await chrome.action.setBadgeBackgroundColor({ ...where, color: "#9B3328" });
  await chrome.action.setTitle({ ...where, title: "Start Goatload and try again" });
}

chrome.contextMenus.onClicked.addListener(createMenuClick({
  ...deps, grabVideo, tellNotRunning, download: (url) => chrome.downloads.download({ url }),
}));
