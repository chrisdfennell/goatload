using System.Text.Json;
using System.Text.Json.Nodes;
using Goatload.Core.Files;

namespace Goatload.Core.Ipc;

/// <summary>Browser window bounds from the extension's window: {left, top, width, height}.</summary>
public readonly record struct ScreenRect(double X, double Y, double Width, double Height);

public sealed record CatchRequest(
    Uri Url, Uri? FinalUrl, Uri? Referrer, string? FileName, long? Size, string? Mime,
    string? Cookies, string? UserAgent, ScreenRect? Window, bool Private);

/// <summary>Validation of everything that arrives on the pipe: it may come from any local process, so trust nothing.</summary>
public static class Messages
{
    public const int MaxUrl = 8192;
    public const int MaxCookies = 16 * 1024;
    public const int MaxUserAgent = 1024;
    private const int MaxMime = 256;
    private static readonly string[] Types = ["catch", "hello", "args", "quit"];

    /// <returns>The message type when it is one we know, else null.</returns>
    public static string? TypeOf(JsonElement e) =>
        e.ValueKind == JsonValueKind.Object && e.TryGetProperty("type", out var t) && t.ValueKind == JsonValueKind.String
        && Types.Contains(t.GetString()) ? t.GetString() : null;

    public static bool TryParseCatch(JsonElement e, out CatchRequest? req, out string? error)
    {
        req = null;
        if (TypeOf(e) != "catch") { error = "not a catch message"; return false; }
        var url = WebUrl(Str(e, "url"));
        if (url == null) { error = "url must be an absolute http, https or ftp URL"; return false; }

        var name = Str(e, "filename");
        req = new CatchRequest(
            url,
            WebUrl(Str(e, "finalUrl")),
            WebUrl(Str(e, "referrer")),
            string.IsNullOrWhiteSpace(name) ? null : FileNames.Sanitize(name),
            e.TryGetProperty("fileSize", out var sz) && sz.ValueKind == JsonValueKind.Number && sz.TryGetInt64(out var n) && n >= 0 ? n : null,
            Cap(Str(e, "mime"), MaxMime),
            CapCookies(Str(e, "cookies")),
            Cap(Str(e, "userAgent"), MaxUserAgent),
            Window(e),
            e.TryGetProperty("private", out var p) && p.ValueKind == JsonValueKind.True);
        error = null;
        return true;
    }

    public static byte[] Reply(bool ok, bool accepted, Settings s) => JsonSerializer.SerializeToUtf8Bytes(new JsonObject
    {
        ["ok"] = ok,
        ["accepted"] = accepted,
        ["rules"] = new JsonObject
        {
            ["minBytes"] = s.MinCatchBytes,
            ["excludedExts"] = new JsonArray([.. s.ExcludedExts.Select(x => (JsonNode)x)]),
        },
    });

    public static byte[] Error(string error) =>
        JsonSerializer.SerializeToUtf8Bytes(new JsonObject { ["ok"] = false, ["error"] = error });

    public static Uri? WebUrl(string? s) =>
        !string.IsNullOrEmpty(s) && s.Length <= MaxUrl && !s.Any(char.IsControl) && Uri.TryCreate(s, UriKind.Absolute, out var u)
        && (u.Scheme == Uri.UriSchemeHttp || u.Scheme == Uri.UriSchemeHttps || u.Scheme == Uri.UriSchemeFtp) ? u : null;

    private static string? Str(JsonElement e, string key) =>
        e.TryGetProperty(key, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;

    // These end up as HTTP header values: no CR/LF or other control characters, ever.
    private static string? Clean(string? s) => s == null || !s.Any(char.IsControl) ? s : string.Concat(s.Where(c => !char.IsControl(c)));

    private static string? Cap(string? s, int max)
    {
        s = Clean(s);
        return string.IsNullOrEmpty(s) ? null : s.Length <= max ? s : s[..max];
    }

    private static string? CapCookies(string? s)
    {
        s = Clean(s);
        if (string.IsNullOrEmpty(s) || s.Length <= MaxCookies) return string.IsNullOrEmpty(s) ? null : s;
        // Cut at a cookie boundary so no half cookie is sent.
        var cut = s.LastIndexOf("; ", MaxCookies, StringComparison.Ordinal);
        return cut > 0 ? s[..cut] : null;
    }

    private static ScreenRect? Window(JsonElement e)
    {
        if (!e.TryGetProperty("window", out var w) || w.ValueKind != JsonValueKind.Object) return null;
        double? D(string k) => w.TryGetProperty(k, out var v) && v.ValueKind == JsonValueKind.Number ? v.GetDouble() : null;
        return D("left") is { } x && D("top") is { } y && D("width") is { } width && D("height") is { } h && width > 0 && h > 0
            ? new ScreenRect(x, y, width, h) : null;
    }
}
