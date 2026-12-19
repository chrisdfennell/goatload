// Firefox only. Its downloads.pause closes the connection and keeps the partial file, so resume asks for the rest
// with a Range request; a server without range support answers 200 and Firefox fails the download. So a declined
// download that fails right after resuming is started again from the start (bypassed, so it isn't caught again).
// Chromium's pause only stalls the stream and never needs this.
const WATCH_MS = 30_000; // the refusal comes with the first response; later failures are ordinary network trouble

export function resumeOrRestart(api, bypass) {
  return async (id) => {
    const [item] = await api.search({ id });
    let restarted = false; // Firefox both rejects resume() and reports the failure: start it again only once
    const restart = async () => {
      if (!item || restarted) return;
      restarted = true;
      await api.erase({ id }).catch(() => {});
      bypass.add(item.url);
      await api.download({ url: item.url, ...(item.cookieStoreId ? { cookieStoreId: item.cookieStoreId } : {}) });
    };

    let timer = 0;
    const done = () => { clearTimeout(timer); api.onChanged.removeListener(listener); };
    const listener = (d) => {
      if (d.id !== id) return;
      if (d.state?.current === "complete") done();
      const error = d.error?.current;
      if (!error) return;
      done();
      if (error !== "USER_CANCELED") restart().catch(() => {});
    };
    api.onChanged.addListener(listener);
    timer = setTimeout(done, WATCH_MS);
    try {
      await api.resume(id);
    } catch {
      done();
      await restart();
    }
  };
}
