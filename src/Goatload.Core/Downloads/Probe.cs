using System.Net;
using Goatload.Core.Files;
using Goatload.Core.Store;

namespace Goatload.Core.Downloads;

public sealed record ProbeResult(string? FileName, long? Size);

/// <summary>Asks the server for a file's name and size without downloading it (the browser often hasn't parsed them yet).</summary>
public static class Probe
{
    public static async Task<ProbeResult> GetAsync(HttpClient http, Uri url, RequestHeaders? headers, CancellationToken ct)
    {
        try
        {
            using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
            cts.CancelAfter(TimeSpan.FromSeconds(10));
            using var req = new HttpRequestMessage(HttpMethod.Get, url);
            req.Headers.Range = new System.Net.Http.Headers.RangeHeaderValue(0, 0);
            if (headers?.Cookie is { Length: > 0 } c) req.Headers.TryAddWithoutValidation("Cookie", c);
            if (headers?.Referer is { Length: > 0 } r) req.Headers.TryAddWithoutValidation("Referer", r);
            if (headers?.UserAgent is { Length: > 0 } ua) req.Headers.TryAddWithoutValidation("User-Agent", ua);

            using var resp = await http.SendAsync(req, HttpCompletionOption.ResponseHeadersRead, cts.Token);
            if (!resp.IsSuccessStatusCode) return new ProbeResult(null, null);

            var cd = resp.Content.Headers.ContentDisposition;
            var raw = cd?.FileNameStar ?? cd?.FileName?.Trim('"');
            var name = string.IsNullOrWhiteSpace(raw) ? null : FileNames.Sanitize(raw);

            long? size = resp.StatusCode == HttpStatusCode.PartialContent
                ? resp.Content.Headers.ContentRange?.Length
                : resp.Content.Headers.ContentLength;
            return new ProbeResult(name, size);
        }
        catch (Exception e) when (e is HttpRequestException or OperationCanceledException or InvalidOperationException)
        {
            return new ProbeResult(null, null);
        }
    }
}
