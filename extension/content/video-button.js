// The Goatload button over a playing or hovered <video>: goat mark + "Goatload", hay on graphite.
(() => {
  if (window.__goatloadButton) return;
  window.__goatloadButton = true;

  const MARK = "M7 35C9 28 17 21 28 19C35 18 41 19 45 23L50 33L52 54L37 56C35 48 31 43 25 43C19 43 14 43 11 41C8 40 6 38 7 35Z" +
    "M29 21C30 10 42 3 53 6C59 8 62 14 60 21C57 15 50 11 43 13C38 15 36 18 37 22Z" +
    "M43 27C49 24 57 25 63 30C57 33 50 33 45 31Z M19 42L23 53L27 42Z";
  const MIN_W = 200, MIN_H = 120; // no button on thumbnails and tiny previews

  const host = document.createElement("goatload-button");
  host.style.cssText = "all:initial;position:fixed;z-index:2147483647;display:none;";
  const root = host.attachShadow({ mode: "closed" });
  root.innerHTML = `
    <style>
      button { all: initial; box-sizing: border-box; display: flex; align-items: center; gap: 6px; cursor: pointer;
        height: 28px; padding: 0 10px 0 8px; background: #1E2023; color: #D8A93E; border: 1px solid #D8A93E; border-radius: 0;
        font: 600 13px/1 "Bahnschrift SemiBold SemiCondensed", Bahnschrift, "Segoe UI", sans-serif; letter-spacing: .04em;
        box-shadow: 0 2px 8px rgba(0,0,0,.45); }
      button:hover { background: #D8A93E; color: #1E2023; }
      button:hover svg { fill: #1E2023; }
      button[disabled] { opacity: .7; cursor: default; }
      svg { width: 16px; height: 16px; fill: #D8A93E; }
    </style>
    <button type="button" title="Download this video with Goatload">
      <svg viewBox="0 0 64 64" aria-hidden="true"><path/></svg>
      <span>Goatload</span>
    </button>`;
  root.querySelector("path").setAttribute("d", MARK); // static markup above: no value is ever parsed as HTML
  const button = root.querySelector("button");
  const label = root.querySelector("span");

  let current = null, hideTimer = 0, frame = 0;

  const place = () => {
    frame = 0;
    if (!current || host.style.display === "none") return;
    const r = current.getBoundingClientRect();
    if (!current.isConnected || r.width < MIN_W || r.height < MIN_H) { hide(); return; }
    host.style.left = `${Math.max(0, r.left) + 8}px`;
    host.style.top = `${Math.max(0, r.top) + 8}px`;
  };
  const schedule = () => { if (!frame) frame = requestAnimationFrame(place); };

  function show(video) {
    const r = video.getBoundingClientRect();
    if (r.width < MIN_W || r.height < MIN_H) return;
    if (!host.isConnected) document.documentElement.appendChild(host);
    current = video;
    clearTimeout(hideTimer);
    host.style.display = "block";
    place();
  }
  function hide() { host.style.display = "none"; current = null; }
  const hideSoon = () => { clearTimeout(hideTimer); hideTimer = setTimeout(hide, 2000); };

  document.addEventListener("play", (e) => { if (e.target instanceof HTMLVideoElement) { show(e.target); hideSoon(); } }, true);
  // Players lay controls over the <video>, so look at everything under the pointer, not just the target.
  let lastMove = 0;
  document.addEventListener("pointermove", (e) => {
    if (e.timeStamp - lastMove < 100) return;
    lastMove = e.timeStamp;
    const v = document.elementsFromPoint(e.clientX, e.clientY).find((el) => el instanceof HTMLVideoElement);
    if (v) show(v);
    else if (current) hideSoon();
  }, { capture: true, passive: true });
  host.addEventListener("pointerenter", () => clearTimeout(hideTimer));
  host.addEventListener("pointerleave", hideSoon);
  addEventListener("scroll", schedule, true);
  addEventListener("resize", schedule);

  button.addEventListener("click", async (e) => {
    if (!e.isTrusted || !current) return; // page scripts can't press it for the user
    button.disabled = true;
    label.textContent = "Sending…";
    let ok = false;
    try { ok = await chrome.runtime.sendMessage({ type: "grabVideo", src: current.currentSrc || current.src || null }); } catch { ok = false; }
    label.textContent = ok ? "Sent" : "Goatload not running";
    setTimeout(() => { label.textContent = "Goatload"; button.disabled = false; }, 2000);
  });
})();
