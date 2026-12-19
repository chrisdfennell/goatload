// End-to-end check of the extension in real Edge over CDP: node extension/scripts/edge-e2e.mjs
// Throwaway profile (its own Edge instance, never the everyday one) loading this extension folder unpacked.
// Only "hello" reaches the running Goatload; sendNativeMessage is stubbed before any catch or video grab,
// so no catch box opens. Needs Goatload installed (native host registered) for the hello check.
import { spawn } from "node:child_process";
import http from "node:http";
import fs from "node:fs";
import os from "node:os";
import path from "node:path";
import { fileURLToPath } from "node:url";

const extDir = process.argv[2] ?? fileURLToPath(new URL("..", import.meta.url));
const work = process.argv[3] ?? path.join(os.tmpdir(), "goatload-edge-e2e");
const EDGE = "C:/Program Files (x86)/Microsoft/Edge/Application/msedge.exe";
const EXT_ID = "ffghlcncmnfmonecoogkmehoinckmofk";
const sleep = (ms) => new Promise((r) => setTimeout(r, ms));
const results = [];
const check = (name, ok, detail = "") => { results.push({ name, ok }); console.log(`${ok ? "PASS" : "FAIL"} ${name}${detail ? " :: " + detail : ""}`); };

// --- local test server ---
const MB = 1048576;
const server = http.createServer((req, res) => {
  const page = (body) => { res.writeHead(200, { "content-type": "text/html" }); res.end(`<!doctype html><body style="margin:0">${body}</body>`); };
  const file = (size, slow) => {
    res.writeHead(200, { "content-type": "application/octet-stream", "content-length": size, "content-disposition": `attachment; filename="${req.url.slice(1)}"` });
    if (!slow) return res.end(Buffer.alloc(size));
    let sent = 0; const step = Math.ceil(size / 20);
    const t = setInterval(() => { const n = Math.min(step, size - sent); res.write(Buffer.alloc(n)); sent += n; if (sent >= size) { clearInterval(t); res.end(); } }, 200);
    res.on("close", () => clearInterval(t));
  };
  switch (req.url) {
    case "/video.html": return page(`<video src="/clip.mp4" width="640" height="360" muted style="background:#000"></video>`);
    case "/clip.mp4": res.writeHead(200, { "content-type": "video/mp4", "content-length": 4096 }); return res.end(Buffer.alloc(4096));
    case "/blob.html": return page(`<video width="640" height="360" muted style="background:#000"></video><script>setTimeout(()=>{const v=document.querySelector('video');v.src=URL.createObjectURL(new MediaSource());},800)</script>`);
    case "/dl.html": return page(["small", "big", "big2", "big3"].map((n, i) => `<p><a id="${n}" href="/${n}.bin" style="display:inline-block;width:300px;height:40px;margin:${i ? 20 : 40}px">${n}</a></p>`).join(""));
    case "/small.bin": return file(100 * 1024, false);
    case "/big.bin": case "/big2.bin": case "/big3.bin": return file(2 * MB, true);
    case "/favicon.ico": res.writeHead(204); return res.end();
    default: res.writeHead(404); res.end();
  }
});
await new Promise((r) => server.listen(0, "127.0.0.1", r));
const ORIGIN = `http://127.0.0.1:${server.address().port}`;

// --- throwaway Edge ---
const udd = path.join(work, "profile"), dlDir = path.join(work, "downloads");
fs.rmSync(udd, { recursive: true, force: true }); fs.rmSync(dlDir, { recursive: true, force: true });
fs.mkdirSync(path.join(udd, "Default"), { recursive: true }); fs.mkdirSync(dlDir, { recursive: true });
fs.writeFileSync(path.join(udd, "Default", "Preferences"), JSON.stringify({ download: { default_directory: dlDir, prompt_for_download: false, directory_upgrade: true }, savefile: { default_directory: dlDir } }));
const edge = spawn(EDGE, [`--user-data-dir=${udd}`, "--remote-debugging-port=0", `--load-extension=${extDir}`,
  "--disable-features=DisableLoadExtensionCommandLineSwitch", "--no-first-run", "--no-default-browser-check", "--disable-sync", "about:blank"], { stdio: "ignore" });
let port;
for (let i = 0; i < 100 && !port; i++) { await sleep(200); try { port = fs.readFileSync(path.join(udd, "DevToolsActivePort"), "utf8").split("\n")[0]; } catch {} }
const ver = await (await fetch(`http://127.0.0.1:${port}/json/version`)).json();
console.log("Edge:", ver.Browser);

// --- CDP ---
const ws = new WebSocket(ver.webSocketDebuggerUrl);
await new Promise((r) => ws.addEventListener("open", r));
let nextId = 1; const pending = new Map(); const listeners = [];
ws.addEventListener("message", (ev) => {
  const m = JSON.parse(ev.data);
  if (m.id && pending.has(m.id)) { const { res, rej } = pending.get(m.id); pending.delete(m.id); m.error ? rej(new Error(JSON.stringify(m.error))) : res(m.result); }
  else listeners.forEach((l) => l(m));
});
const send = (method, params = {}, sessionId) => new Promise((res, rej) => { const id = nextId++; pending.set(id, { res, rej }); ws.send(JSON.stringify({ id, method, params, sessionId })); });
async function evalIn(sessionId, expression) {
  const r = await send("Runtime.evaluate", { expression, awaitPromise: true, returnByValue: true }, sessionId);
  if (r.exceptionDetails) throw new Error(r.exceptionDetails.exception?.description || r.exceptionDetails.text);
  return r.result.value;
}
const logs = [];
listeners.push((m) => {
  if (m.method === "Runtime.exceptionThrown") logs.push(`[${m.sessionId?.slice(0, 6)}] exception: ${m.params.exceptionDetails.exception?.description || m.params.exceptionDetails.text}`);
  if (m.method === "Runtime.consoleAPICalled" && ["error", "warning", "assert"].includes(m.params.type)) logs.push(`[${m.sessionId?.slice(0, 6)}] console.${m.params.type}: ${m.params.args.map((a) => a.value ?? a.description).join(" ")}`);
  if (m.method === "Log.entryAdded" && ["error", "warning"].includes(m.params.entry.level)) logs.push(`[${m.sessionId?.slice(0, 6)}] log.${m.params.entry.level}: ${m.params.entry.text} ${m.params.entry.url || ""}`);
});

async function findTarget(pred, tries = 50) {
  for (let i = 0; i < tries; i++) { const { targetInfos } = await send("Target.getTargets"); const t = targetInfos.find(pred); if (t) return t; await sleep(200); }
  return null;
}
const attach = async (targetId) => { const { sessionId } = await send("Target.attachToTarget", { targetId, flatten: true }); await send("Runtime.enable", {}, sessionId).catch(() => {}); return sessionId; };

try {
  let sw = await findTarget((t) => t.type === "service_worker" && t.url.startsWith(`chrome-extension://${EXT_ID}/`));
  check("extension loads in Edge with the fixed unpacked ID", !!sw, sw?.url);
  if (!sw) throw new Error("no service worker");

  // Clean start: reload the extension with auto-attach on, so the fresh worker is caught from its first line.
  let swSession = await attach(sw.targetId);
  const fresh = new Promise((resolve) => listeners.push(async (m) => {
    if (m.method !== "Target.attachedToTarget") return;
    const s = m.params.sessionId;
    await send("Runtime.enable", {}, s).catch(() => {}); await send("Log.enable", {}, s).catch(() => {});
    await send("Runtime.runIfWaitingForDebugger", {}, s).catch(() => {});
    if (m.params.targetInfo.type === "service_worker" && m.params.targetInfo.url.includes(EXT_ID)) resolve(s);
  }));
  await send("Target.setAutoAttach", { autoAttach: true, waitForDebuggerOnStart: true, flatten: true });
  await evalIn(swSession, "chrome.runtime.reload(); true").catch(() => {});
  swSession = await Promise.race([fresh, sleep(10000).then(() => null)]);
  check("service worker restarts after a reload", !!swSession);
  await sleep(3000); // onInstalled: menus + hello with the real Goatload
  check("service worker started with no errors or warnings", logs.length === 0, logs.join(" | "));
  const wired = await evalIn(swSession, `[chrome.downloads.onCreated, chrome.webRequest.onHeadersReceived, chrome.runtime.onMessage, chrome.contextMenus.onClicked, chrome.runtime.onInstalled, chrome.tabs.onRemoved].every((e) => e.hasListeners())`);
  check("all listeners registered", wired);

  // Native hello with Chris's running Goatload (harmless: it only returns settings).
  const hello = await evalIn(swSession, `chrome.runtime.sendNativeMessage("com.goatload.host", { type: "hello" })`).catch((e) => ({ error: e.message }));
  check("native hello round trip with the running Goatload", hello?.ok === true, JSON.stringify({ ok: hello?.ok, accepted: hello?.accepted, rules: hello?.rules, error: hello?.error }));
  const stored = await evalIn(swSession, `chrome.storage.local.get("rules").then((r) => r.rules ?? null)`);
  check("onInstalled hello stored Goatload's rules", !!stored && typeof stored.minBytes === "number", JSON.stringify(stored));
  check("downloads.setUiOptions exists in Edge", await evalIn(swSession, `typeof chrome.downloads.setUiOptions === "function"`));

  const menus = await evalIn(swSession, `Promise.all(["goatload-download","goatload-video","goatload-download-private","goatload-video-private","not-a-menu"].map((id) => chrome.contextMenus.update(id, {}).then(() => true, () => false)))`);
  check("four context menus exist (and a bogus id does not)", JSON.stringify(menus) === "[true,true,true,true,false]", JSON.stringify(menus));

  // From here on nothing reaches Goatload: the native call is a recorder.
  const installStub = () => evalIn(swSession, `(() => { if (!chrome.runtime.sendNativeMessage.__stub) { globalThis.__sent = []; const f = async (host, msg) => { __sent.push(msg); return globalThis.__reply ?? null; }; f.__stub = true; chrome.runtime.sendNativeMessage = f; } return chrome.runtime.sendNativeMessage.__stub === true; })()`);
  const stubOk = async () => { if (!(await installStub())) throw new Error("stub not in place: stopping before anything reaches Goatload"); };
  await stubOk();
  await evalIn(swSession, `chrome.storage.local.set({ rules: { minBytes: 1048576, excludedExts: [] } }).then(() => true)`);
  const sent = () => evalIn(swSession, `__sent.map((m) => ({ type: m.type, url: m.url, pageUrl: m.pageUrl, streams: m.streams, private: m.private }))`);

  // --- video ---
  const openTab = async (url) => {
    const { targetId } = await send("Target.createTarget", { url });
    const s = await attach(targetId);
    await sleep(2500);
    const tabId = await evalIn(swSession, `chrome.tabs.query({ url: ${JSON.stringify(url)} }).then((t) => t[0]?.id)`);
    return { targetId, s, tabId };
  };
  const tabState = (tabId) => evalIn(swSession, `Promise.all([chrome.action.getBadgeText({ tabId: ${tabId} }), chrome.storage.session.get("tab:${tabId}")]).then(([b, s]) => ({ badge: b, streams: s["tab:${tabId}"] ?? [] }))`);

  const vid = await openTab(`${ORIGIN}/video.html`);
  let st = await tabState(vid.tabId);
  check("<video> page: badge shows a count", st.badge === "1", JSON.stringify(st));
  check("<video> page: the file is listed", st.streams.some((x) => x.url === `${ORIGIN}/clip.mp4` && x.kind === "file"), JSON.stringify(st.streams));

  const blob = await openTab(`${ORIGIN}/blob.html`);
  st = await tabState(blob.tabId);
  check("blob: MSE page: badge shows a count", st.badge === "1", JSON.stringify(st));
  check("blob: MSE page: the page itself is listed", st.streams.some((x) => x.url === `${ORIGIN}/blob.html` && x.kind === "page"), JSON.stringify(st.streams));

  // Popup on each tab: openPopup works on the active tab of the focused window.
  for (const [name, t, expect] of [["<video>", vid, "File"], ["blob:", blob, "Page"]]) {
    await send("Target.activateTarget", { targetId: t.targetId }); await sleep(500);
    const opened = await evalIn(swSession, `chrome.action.openPopup().then(() => true, (e) => String(e))`);
    const pop = await findTarget((x) => x.url === `chrome-extension://${EXT_ID}/popup.html`, 25);
    if (!pop) { check(`${name} popup opens`, false, String(opened)); continue; }
    const ps = await attach(pop.targetId); await sleep(700);
    const rows = await evalIn(ps, `[...document.querySelectorAll("#list li")].map((li) => li.innerText.replace(/\\s+/g, " "))`);
    check(`${name} popup shows the row`, rows.length === 1 && rows[0].startsWith(expect), JSON.stringify(rows));
    await stubOk();
    await evalIn(swSession, `(__sent = [], globalThis.__reply = null, true)`);
    await evalIn(ps, `document.querySelector("#list button").click(), true`).catch(() => {});
    await sleep(800);
    const s = await sent();
    check(`${name} popup Grab builds the video message (stubbed)`, s.length === 1 && s[0].type === "video" && s[0].pageUrl === `${ORIGIN}/${name === "blob:" ? "blob" : "video"}.html`, JSON.stringify(s));
    await send("Target.closeTarget", { targetId: pop.targetId }).catch(() => {});
  }

  // Button over the <video>: hover, then a trusted click (stubbed).
  await send("Target.activateTarget", { targetId: vid.targetId }); await sleep(400);
  await send("Input.dispatchMouseEvent", { type: "mouseMoved", x: 300, y: 200 }, vid.s); await sleep(400);
  const pos = await evalIn(vid.s, `(() => { const h = document.querySelector("goatload-button"); return h && h.style.display !== "none" ? { x: parseFloat(h.style.left), y: parseFloat(h.style.top) } : null; })()`);
  check("button appears over the hovered <video>", !!pos, JSON.stringify(pos));
  if (pos) {
    await stubOk(); await evalIn(swSession, `(__sent = [], true)`);
    for (const type of ["mouseMoved", "mousePressed", "mouseReleased"]) await send("Input.dispatchMouseEvent", { type, x: pos.x + 20, y: pos.y + 14, button: "left", clickCount: 1 }, vid.s);
    await sleep(800);
    const s = await sent();
    check("button click sends the video with its src first (stubbed)", s.length === 1 && s[0].type === "video" && s[0].streams?.[0]?.url === `${ORIGIN}/clip.mp4`, JSON.stringify(s));
  }

  // --- downloads ---
  const dl = await openTab(`${ORIGIN}/dl.html`);
  await send("Target.activateTarget", { targetId: dl.targetId }); await sleep(300);
  const click = async (id, modifiers = 0) => {
    const r = await evalIn(dl.s, `(() => { const b = document.getElementById("${id}").getBoundingClientRect(); return { x: b.left + 20, y: b.top + 10 }; })()`);
    for (const type of ["mouseMoved", "mousePressed", "mouseReleased"]) await send("Input.dispatchMouseEvent", { type, x: r.x, y: r.y, button: "left", clickCount: 1, modifiers }, dl.s);
  };
  const item = (file) => evalIn(swSession, `chrome.downloads.search({ url: "${ORIGIN}/${file}" }).then((l) => l.map((d) => ({ state: d.state, bytes: d.bytesReceived, total: d.totalBytes, error: d.error ?? null })))`);
  const waitDone = async (file) => { for (let i = 0; i < 40; i++) { const l = await item(file); if (l.length && l[0].state !== "in_progress") return l; await sleep(250); } return item(file); };

  await stubOk(); await evalIn(swSession, `(__sent = [], globalThis.__reply = null, true)`);
  await click("small"); let d = await waitDone("small.bin");
  check("100 KB download stays in Edge and completes", d[0]?.state === "complete" && (await sent()).length === 0, JSON.stringify({ d, sent: await sent() }));

  await stubOk(); await evalIn(swSession, `(__sent = [], globalThis.__reply = { ok: true, accepted: false }, true)`);
  await click("big"); d = await waitDone("big.bin");
  let s = await sent();
  check("2 MB download is offered to Goatload (stubbed) and, declined, finishes in Edge", s.length === 1 && s[0].type === "catch" && s[0].url === `${ORIGIN}/big.bin` && d[0]?.state === "complete", JSON.stringify({ d, s }));

  await stubOk(); await evalIn(swSession, `(__sent = [], globalThis.__reply = { ok: true, accepted: true }, true)`);
  await click("big2"); await sleep(2000); d = await item("big2.bin");
  s = await sent();
  check("2 MB download accepted (stubbed): cancelled and erased from Edge", s.length === 1 && s[0].url === `${ORIGIN}/big2.bin` && d.length === 0, JSON.stringify({ d, s }));

  await stubOk(); await evalIn(swSession, `(__sent = [], globalThis.__reply = { ok: true, accepted: true }, true)`);
  await click("big3", 1 /* Alt */); d = await waitDone("big3.bin");
  s = await sent();
  check("Alt+click 2 MB download stays in Edge", d[0]?.state === "complete" && s.length === 0, JSON.stringify({ d, s }));
  console.log("files in the throwaway download folder:", fs.readdirSync(dlDir).join(", "));
  if (logs.length) console.log("logs seen during the run:\n  " + logs.join("\n  "));
} catch (e) {
  check("run", false, e.stack);
} finally {
  await send("Browser.close").catch(() => {});
  ws.close(); server.close();
  await sleep(1500);
  try { edge.kill(); } catch {}
  fs.rmSync(work, { recursive: true, force: true, maxRetries: 5, retryDelay: 500 });
  const failed = results.filter((r) => !r.ok).length;
  console.log(`\n${results.length - failed}/${results.length} passed`);
  process.exit(failed ? 1 : 0);
}
