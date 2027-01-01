using System.Net.Http;
using System.Text.Json;
using Goatload.Core.Downloads;
using Goatload.Core.Files;
using Goatload.Core.Ipc;
using Goatload.Core.Private;
using Goatload.Core.Store;
using Goatload.Core.Video;

namespace Goatload.App;

/// <summary>Answers everything that arrives on the pipe (from the native host or a second Goatload.exe).</summary>
public sealed class MessageRouter(App app)
{
    private static readonly HttpClient Http = new();
    private readonly TwinCatch _twins = new(TimeProvider.System);

    public async Task<byte[]> HandleAsync(byte[] message)
    {
        JsonElement e;
        try
        {
            using var doc = JsonDocument.Parse(message);
            e = doc.RootElement.Clone();
        }
        catch (JsonException) { return Messages.Error("bad-json"); }

        switch (Messages.TypeOf(e))
        {
            case "hello":
                return Messages.Reply(true, false, app.Settings);
            case "catch":
                return await _twins.AnswerAsync(e, () => CatchAsync(e));
            case "video":
                return await VideoAsync(e);
            case "args":
                var args = e.TryGetProperty("args", out var a) && a.ValueKind == JsonValueKind.Array
                    ? a.EnumerateArray().Where(x => x.ValueKind == JsonValueKind.String).Select(x => x.GetString()!).ToArray()
                    : [];
                _ = app.Dispatcher.InvokeAsync(() => app.OnArgs(args));
                return Messages.Reply(true, false, app.Settings);
            case "cmd":
                // On the UI thread, like the windows: the private lock and the settings live there.
                return await await app.Dispatcher.InvokeAsync(() => app.Commands.RunAsync(e));
            case "quit":
                _ = app.Dispatcher.InvokeAsync(app.Quit);
                return Messages.Reply(true, false, app.Settings);
            default:
                return Messages.Error("unknown-type");
        }
    }

    private async Task<byte[]> CatchAsync(JsonElement e)
    {
        if (!Messages.TryParseCatch(e, out var req, out var error)) return Messages.Error(error!);
        var settings = app.Settings;
        var headers = Headers(req!);

        // Decided first: "Download privately" must never resume (and so publish) a public row of the same link.
        var isPrivate = PrivateRules.DefaultPrivate(req!.Private, Sites, req.Url, req.FinalUrl, req.Referrer);
        var resumed = await app.Manager.ResumeFromCatchAsync(req.Url.OriginalString, req.FinalUrl?.OriginalString, headers, isPrivate);
        if (resumed != null)
        {
            // A public catch can resume a private partial download: the toast must not name it.
            var (title, body) = Notices.Resuming(resumed);
            _ = app.Dispatcher.InvokeAsync(() => app.Tray.Notify(title, body));
            return Messages.Reply(true, true, settings);
        }

        if (settings.ShowCatchBox)
        {
            // Answer at once so the browser cancels its copy; the box opens on the UI thread.
            // Private before private mode is set up: Chris is asked; declined, nothing is added and no box opens.
            _ = app.Dispatcher.InvokeAsync(() =>
            {
                if (!isPrivate || app.EnsurePrivateSetup()) app.ShowCatchBox(req, isPrivate);
            });
        }
        else await AddSilentlyAsync(isPrivate, async p =>
        {
            // The browser is waiting for the answer (Firefox 3 seconds), so the site gets 2 to name the file.
            var name = NamePicker.Settled(req.FileName) ? req.FileName!
                : await NamePicker.AskAsync(Http, req.Url, TimeSpan.FromSeconds(2), req.FileName, req.Mime, headers, req.FinalUrl);
            var category = Categorizer.For(name);
            await app.Manager.AddAsync(ToNewDownload(req, name, Dir(p, category), category, p), start: true);
        });
        return Messages.Reply(true, true, settings);
    }

    private async Task<byte[]> VideoAsync(JsonElement e)
    {
        if (!Messages.TryParseVideo(e, out var video, out var window, out var asked, out var error)) return Messages.Error(error!);
        var settings = app.Settings;
        var isPrivate = PrivateRules.DefaultPrivate(asked, Sites, [video!.PageUrl, .. video.Streams.Select(s => s.Url)]);
        if (settings.ShowCatchBox)
            _ = app.Dispatcher.InvokeAsync(() =>
            {
                if (!isPrivate || app.EnsurePrivateSetup()) app.ShowVideoBox(video, window, isPrivate);
            });
        else
            await AddSilentlyAsync(isPrivate, p =>
                app.Manager.AddVideoAsync(video, DownloadManager.DefaultVideoName(video), Dir(p, Category.Video), null, start: true, p));
        return Messages.Reply(true, true, settings);
    }

    private IReadOnlyList<string> Sites => app.PrivateConfig?.Sites ?? [];

    private string Dir(bool isPrivate, Category category) =>
        PrivateRules.TargetDir(isPrivate, app.PrivateConfig?.Folder ?? "", app.Settings.FolderFor(category));

    /// <summary>
    /// With the catch box off the default decides. A private one before private mode is set up asks Chris first: that
    /// waits for him, so the browser is answered at once and the add follows, private, or not at all when he declines.
    /// A private folder that can't be reached doesn't throw: the manager holds the download Paused and says so.
    /// </summary>
    private async Task AddSilentlyAsync(bool isPrivate, Func<bool, Task> add)
    {
        if (!isPrivate || app.PrivateConfig != null)
        {
            // A public one that fails goes back to the browser (the error reply); a private one never may, so it's
            // answered as taken and Chris is told.
            try { await add(isPrivate); }
            catch (Exception) when (isPrivate)
            {
                _ = app.Dispatcher.InvokeAsync(() => GoatDialog.Problem(null, "Goatload couldn't add the download", "Try it again from the browser."));
            }
            return;
        }
        _ = app.Dispatcher.InvokeAsync(async () =>
        {
            try { if (app.EnsurePrivateSetup()) await add(true); }
            catch (Exception) { GoatDialog.Problem(null, "Goatload couldn't add the download", "Try it again from the browser."); }
        });
    }

    public static RequestHeaders Headers(CatchRequest req) =>
        new(req.Cookies, req.Referrer?.OriginalString, req.UserAgent);

    public static NewDownload ToNewDownload(CatchRequest req, string name, string dir, Category category, bool isPrivate, bool keepName = false) =>
        new(req.Url.OriginalString, req.FinalUrl?.OriginalString, req.Referrer?.OriginalString, name, dir, category, Headers(req), isPrivate, keepName);
}
