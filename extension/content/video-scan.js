// Tells the extension about <video> elements whose source is a plain http(s) URL (a blob: player reports its page).
(() => {
  const seen = new Set();
  const report = (v) => {
    const url = v?.currentSrc || v?.src;
    if (!url || seen.has(url)) return;
    if (/^blob:/i.test(url)) {
      // An MSE player (YouTube and most big sites): its segments aren't whole videos, so offer the page itself.
      seen.add(url);
      chrome.runtime.sendMessage({ type: "sawPlayer" }).catch(() => {});
      return;
    }
    if (!/^https?:/i.test(url)) return;
    seen.add(url);
    chrome.runtime.sendMessage({ type: "sawVideo", url }).catch(() => {});
  };
  document.querySelectorAll("video").forEach(report);
  // Media events don't bubble, so listen in the capture phase.
  for (const ev of ["loadstart", "play"]) document.addEventListener(ev, (e) => e.target instanceof HTMLVideoElement && report(e.target), true);
})();
