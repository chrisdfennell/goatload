using System.Text.Json;
using Goatload.Core.Downloads;
using Goatload.Core.Files;
using Goatload.Core.Ipc;
using Goatload.Core.Store;
using Goatload.Core.Video;

namespace Goatload.App;

/// <summary>Answers everything that arrives on the pipe (from the native host or a second Goatload.exe).</summary>
public sealed class MessageRouter(App app)
{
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
                return await CatchAsync(e);
            case "video":
                return await VideoAsync(e);
            case "args":
                var args = e.TryGetProperty("args", out var a) && a.ValueKind == JsonValueKind.Array
                    ? a.EnumerateArray().Where(x => x.ValueKind == JsonValueKind.String).Select(x => x.GetString()!).ToArray()
                    : [];
                _ = app.Dispatcher.InvokeAsync(() => app.OnArgs(args));
                return Messages.Reply(true, false, app.Settings);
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

        var resumed = await app.Manager.ResumeFromCatchAsync(req!.Url.OriginalString, req.FinalUrl?.OriginalString, headers);
        if (resumed != null)
        {
            _ = app.Dispatcher.InvokeAsync(() => app.Tray.Notify("Resuming", resumed.FileName));
            return Messages.Reply(true, true, settings);
        }

        if (settings.ShowCatchBox)
        {
            // Answer at once so the browser cancels its copy; the box opens on the UI thread.
            _ = app.Dispatcher.InvokeAsync(() => app.ShowCatchBox(req));
        }
        else
        {
            var name = req.FileName ?? FileNames.FromUrl(req.FinalUrl ?? req.Url);
            var category = Categorizer.For(name);
            await app.Manager.AddAsync(ToNewDownload(req, name, settings.FolderFor(category), category), start: true);
        }
        return Messages.Reply(true, true, settings);
    }

    private async Task<byte[]> VideoAsync(JsonElement e)
    {
        if (!Messages.TryParseVideo(e, out var video, out var window, out var isPrivate, out var error)) return Messages.Error(error!);
        var settings = app.Settings;
        if (settings.ShowCatchBox)
            _ = app.Dispatcher.InvokeAsync(() => app.ShowVideoBox(video!, window, isPrivate));
        else
            await app.Manager.AddVideoAsync(video!, DownloadManager.DefaultVideoName(video!), settings.FolderFor(Category.Video), null, start: true, isPrivate);
        return Messages.Reply(true, true, settings);
    }

    public static RequestHeaders Headers(CatchRequest req) =>
        new(req.Cookies, req.Referrer?.OriginalString, req.UserAgent);

    public static NewDownload ToNewDownload(CatchRequest req, string name, string dir, Category category) =>
        new(req.Url.OriginalString, req.FinalUrl?.OriginalString, req.Referrer?.OriginalString, name, dir, category, Headers(req), req.Private);
}
