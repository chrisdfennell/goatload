import { createCatcher, buildCatchMessage } from "./lib/catch.js";
import { createBypass } from "./lib/bypass.js";
import { DEFAULT_RULES } from "./lib/rules.js";

const HOST = "com.goatload.host";
const MENU_ID = "goatload-download";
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
    resume: (id) => chrome.downloads.resume(id),
    cancel: (id) => chrome.downloads.cancel(id),
    erase: (query) => chrome.downloads.erase(query),
    setUi: (enabled) => chrome.downloads.setUiOptions?.({ enabled }),
  },
  sendNative, getCookies, getWindow, getRules, setRules, bypass,
  userAgent: navigator.userAgent,
};

chrome.downloads.onCreated.addListener(createCatcher(deps));

chrome.runtime.onMessage.addListener((msg, sender) => {
  if (sender.id === chrome.runtime.id && msg?.type === "bypass" && typeof msg.url === "string") bypass.add(msg.url);
});

async function hello() {
  try {
    const reply = await sendNative({ type: "hello" });
    if (reply?.rules) await setRules(reply.rules);
    if (reply?.ok === true) await deps.downloads.setUi(false);
  } catch { /* Goatload not installed or not registered: rules stay as they were */ }
}

chrome.runtime.onInstalled.addListener(() => {
  chrome.contextMenus.create({ id: MENU_ID, title: "Download with Goatload", contexts: ["link", "image"] });
  hello();
});
chrome.runtime.onStartup.addListener(hello);

chrome.contextMenus.onClicked.addListener(async (info) => {
  if (info.menuItemId !== MENU_ID) return;
  const url = info.linkUrl || info.srcUrl;
  if (!url) return;
  const item = { url, finalUrl: null, referrer: info.pageUrl || null, filename: "", totalBytes: 0, fileSize: -1, mime: null };
  let reply = null;
  try {
    const [cookies, window] = await Promise.all([getCookies(url), getWindow()]);
    reply = await sendNative(buildCatchMessage(item, { cookies, userAgent: navigator.userAgent, window, private: false }));
  } catch { reply = null; }
  if (reply?.accepted === true) {
    if (reply.rules) await setRules(reply.rules);
    return;
  }
  // Goatload didn't take it: never lose the download, let the browser have it (and not catch it again).
  bypass.add(url);
  chrome.downloads.download({ url }).catch(() => {});
});
