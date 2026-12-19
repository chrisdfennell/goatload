// Alt+click on a link: let the browser keep that one download (Goatload skips it once).
document.addEventListener("click", (event) => {
  if (!event.altKey) return;
  const link = event.target instanceof Element ? event.target.closest("a[href]") : null;
  if (link) chrome.runtime.sendMessage({ type: "bypass", url: link.href }).catch(() => {});
}, true);
