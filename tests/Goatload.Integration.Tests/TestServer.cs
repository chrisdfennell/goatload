using System.Collections.Concurrent;
using System.Net;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace Goatload.Integration.Tests;

public sealed record SeenRequest(string Path, string? Range, string? Cookie, string? Referer, string? UserAgent);

/// <summary>Kestrel on 127.0.0.1 with a range-capable file, a no-range variant and a few odd endpoints.</summary>
public sealed class TestServer : IAsyncDisposable
{
    private static readonly Lazy<byte[]> Big = new(() =>
    {
        var b = new byte[64 * 1024 * 1024];
        new Random(42).NextBytes(b);
        return b;
    });

    private readonly WebApplication _app;
    private readonly ConcurrentDictionary<string, string> _static = new(StringComparer.OrdinalIgnoreCase);

    public Uri BaseUri { get; }
    public ConcurrentQueue<SeenRequest> Requests { get; } = new();
    public byte[] BigFile => Big.Value;
    /// <summary>When set, /file/* answers 403 unless the Cookie header contains this.</summary>
    public string? RequiredCookie { get; set; }
    /// <summary>When set, replaces every request's ?kbps= throttle, live (0 = full speed).</summary>
    public int? KbpsOverride { get; set; }

    private TestServer(WebApplication app)
    {
        _app = app;
        var addr = app.Services.GetRequiredService<IServer>().Features.Get<IServerAddressesFeature>()!.Addresses.First();
        BaseUri = new Uri(addr.TrimEnd('/') + "/");
    }

    public static async Task<TestServer> StartAsync()
    {
        var builder = WebApplication.CreateSlimBuilder();
        builder.Logging.ClearProviders();
        builder.WebHost.UseKestrel(o => o.Listen(IPAddress.Loopback, 0));
        var app = builder.Build();
        TestServer? self = null;
        app.Run(ctx => self!.HandleAsync(ctx));
        await app.StartAsync();
        self = new TestServer(app);
        return self;
    }

    public Uri Url(string pathAndQuery) => new(BaseUri, pathAndQuery.TrimStart('/'));

    public void MapStatic(string urlPrefix, string folder) => _static["/" + urlPrefix.Trim('/') + "/"] = folder;

    public async ValueTask DisposeAsync()
    {
        await _app.StopAsync();
        await _app.DisposeAsync();
    }

    private async Task HandleAsync(HttpContext ctx)
    {
        var req = ctx.Request;
        var path = req.Path.Value ?? "/";
        Requests.Enqueue(new SeenRequest(path, req.Headers.Range.FirstOrDefault(), req.Headers.Cookie.FirstOrDefault(),
            req.Headers.Referer.FirstOrDefault(), req.Headers.UserAgent.FirstOrDefault()));

        if (path.StartsWith("/file/"))
        {
            if (RequiredCookie != null && !(req.Headers.Cookie.ToString().Contains(RequiredCookie)))
            {
                ctx.Response.StatusCode = 403;
                return;
            }
            int.TryParse(req.Query["kbps"], out var kbps);
            await ServeAsync(ctx, BigFile, ranges: true, () => KbpsOverride ?? kbps);
        }
        else if (path.StartsWith("/norange/"))
        {
            await ServeAsync(ctx, BigFile, ranges: false, () => 0);
        }
        else if (path == "/cd")
        {
            ctx.Response.ContentType = "application/pdf";
            ctx.Response.Headers.ContentDisposition = "attachment; filename=\"report final.pdf\"";
            await ctx.Response.WriteAsync("%PDF-1.4 tiny");
        }
        else if (path == "/redirect")
        {
            ctx.Response.Redirect("/file/real.zip");
        }
        else if (path == "/loose")
        {
            ctx.Response.ContentType = "application/zip";
            ctx.Response.Headers.ContentDisposition = "attachment; filename=my pack 1.1"; // no quotes, no extension
            await ctx.Response.WriteAsync("PK");
        }
        else if (path == "/blank")
        {
            ctx.Response.ContentType = "text/html";
            await ctx.Response.WriteAsync("<html><body>nothing</body></html>");
        }
        else if (path == "/forbidden")
        {
            ctx.Response.StatusCode = 403; // a page behind a bot check: yt-dlp can't read it, the browser could
        }
        else if (path == "/links")
        {
            ctx.Response.ContentType = "text/html";
            await ctx.Response.WriteAsync("<title>Two files</title><a href=\"file/one.bin\">one</a> <a href=\"/file/two.zip\">two</a> <a href=\"/about\">about</a>");
        }
        else if (path == "/plain")
        {
            ctx.Response.ContentType = "text/plain";
            await ctx.Response.WriteAsync("nothing here");
        }
        else if (_static.FirstOrDefault(kv => path.StartsWith(kv.Key, StringComparison.OrdinalIgnoreCase)) is { Key: not null } st)
        {
            var file = Path.GetFullPath(Path.Combine(st.Value, Uri.UnescapeDataString(path[st.Key.Length..])));
            if (!file.StartsWith(Path.GetFullPath(st.Value), StringComparison.OrdinalIgnoreCase) || !File.Exists(file))
            {
                ctx.Response.StatusCode = 404;
                return;
            }
            await ServeAsync(ctx, await File.ReadAllBytesAsync(file), ranges: true, () => KbpsOverride ?? 0, TypeOf(file));
        }
        else
        {
            ctx.Response.StatusCode = 404;
        }
    }

    private static string TypeOf(string file) => Path.GetExtension(file).ToLowerInvariant() switch
    {
        ".m3u8" => "application/vnd.apple.mpegurl",
        ".ts" => "video/mp2t",
        ".mp4" => "video/mp4",
        ".html" => "text/html",
        _ => "application/octet-stream",
    };

    private static async Task ServeAsync(HttpContext ctx, byte[] data, bool ranges, Func<int> kbpsNow, string contentType = "application/octet-stream")
    {
        long start = 0, end = data.Length - 1;
        var res = ctx.Response;
        res.ContentType = contentType;
        if (ranges)
        {
            res.Headers.AcceptRanges = "bytes";
            var range = ctx.Request.Headers.Range.ToString();
            if (range.StartsWith("bytes=") && !range.Contains(','))
            {
                var parts = range[6..].Split('-');
                if (!long.TryParse(parts[0], out start) || start >= data.Length)
                {
                    res.StatusCode = 416;
                    res.Headers.ContentRange = $"bytes */{data.Length}";
                    return;
                }
                if (parts.Length > 1 && long.TryParse(parts[1], out var e)) end = Math.Min(e, data.Length - 1);
                res.StatusCode = 206;
                res.Headers.ContentRange = $"bytes {start}-{end}/{data.Length}";
            }
        }
        res.ContentLength = end - start + 1;
        if (ctx.Request.Method == "HEAD") return;

        var sw = System.Diagnostics.Stopwatch.StartNew();
        long sent = 0;
        var lastKbps = kbpsNow();
        const int chunk = 16 * 1024;
        try
        {
            for (var pos = start; pos <= end; pos += chunk)
            {
                var n = (int)Math.Min(chunk, end - pos + 1);
                await res.Body.WriteAsync(data.AsMemory((int)pos, n), ctx.RequestAborted);
                sent += n;
                var kbps = kbpsNow();
                if (kbps != lastKbps) { sw.Restart(); sent = n; lastKbps = kbps; }
                if (kbps > 0)
                {
                    var due = TimeSpan.FromSeconds(sent / (kbps * 1024.0));
                    if (due > sw.Elapsed) await Task.Delay(due - sw.Elapsed, ctx.RequestAborted);
                }
            }
        }
        catch (OperationCanceledException) { }
        catch (IOException) { }
    }
}
