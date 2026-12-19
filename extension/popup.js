const KIND = { hls: "HLS", dash: "DASH", file: "File", page: "Page" };
const $ = (id) => document.getElementById(id);

function size(bytes) {
  if (bytes == null) return "size unknown";
  const units = ["B", "KB", "MB", "GB", "TB"];
  let v = bytes, i = 0;
  while (v >= 1024 && i < units.length - 1) { v /= 1024; i++; }
  return i === 0 ? `${v} B` : `${v.toFixed(1)} ${units[i]}`;
}

function host(url) {
  try { return new URL(url).host; } catch { return url; }
}

async function grab(tabId, url, buttons) {
  buttons.forEach((b) => { b.disabled = true; });
  $("status").className = "";
  $("status").textContent = "Sending to Goatload…";
  const ok = await chrome.runtime.sendMessage({ type: "popupGrab", tabId, url }).catch(() => false);
  if (ok) {
    window.close(); // Goatload's catch box takes it from here
    return;
  }
  $("status").className = "bad";
  $("status").textContent = "Goatload didn't answer. Is it running?";
  buttons.forEach((b) => { b.disabled = false; });
}

const [tab] = await chrome.tabs.query({ active: true, currentWindow: true });
const streams = tab ? await chrome.runtime.sendMessage({ type: "popupList", tabId: tab.id }).catch(() => []) : [];
const buttons = [];

if (!streams?.length) {
  $("empty").hidden = false;
} else {
  $("all").hidden = false;
  buttons.push($("all"));
  $("all").addEventListener("click", () => grab(tab.id, null, buttons));
  for (const s of streams) {
    const li = document.createElement("li");
    const kind = document.createElement("span");
    kind.className = "kind";
    kind.textContent = KIND[s.kind] ?? s.kind;
    const what = document.createElement("div");
    what.className = "what";
    const h = document.createElement("div");
    h.className = "host";
    h.textContent = host(s.url);
    h.title = s.url;
    const z = document.createElement("div");
    z.className = "size";
    z.textContent = s.kind === "file" ? size(s.size) : "quality picked in Goatload";
    what.append(h, z);
    const b = document.createElement("button");
    b.textContent = "Grab";
    b.addEventListener("click", () => grab(tab.id, s.url, buttons));
    buttons.push(b);
    li.append(kind, what, b);
    $("list").append(li);
  }
}
