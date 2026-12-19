// Tells the extension about <video> elements whose source is a plain http(s) URL (blob: players are found by the network sniffer).
(() => {
  const seen = new Set();
  const report = (v) => {
    const url = v?.currentSrc || v?.src;
    if (!url || seen.has(url) || !/^https?:/i.test(url)) return;
    seen.add(url);
    chrome.runtime.sendMessage({ type: "sawVideo", url }).catch(() => {});
  };
  document.querySelectorAll("video").forEach(report);
  // Media events don't bubble, so listen in the capture phase.
  for (const ev of ["loadstart", "play"]) document.addEventListener(ev, (e) => e.target instanceof HTMLVideoElement && report(e.target), true);
})();
