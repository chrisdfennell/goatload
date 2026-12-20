using System.Net.Http.Headers;
using System.Text;
using Goatload.Core.Files;
using Goatload.Core.Store;

namespace Goatload.Core.Grab;

/// <summary>"Grab files from this page": reads a page (or an archive.org item) and lists the files it links to.</summary>
public static class Grabber
{
    public const int MaxFiles = 5000;
    /// <summary>How many folders down "include subfolders" goes.</summary>
    public const int MaxDepth = 3;
    private const int MaxPages = 200;
    private const int MaxBodyBytes = 32 * 1024 * 1024;
    private static readonly TimeSpan PageTimeout = TimeSpan.FromSeconds(30);
    private static readonly string Agent = "Goatload/" + typeof(Grabber).Assembly.GetName().Version?.ToString(3);

    /// <summary>A page worth offering a grab for: an archive.org item, or a link that answers with HTML.</summary>
    public static async Task<bool> IsPageAsync(HttpClient http, Uri url, CancellationToken ct)
    {
        if (ArchiveOrg.Item(url) != null) return true;
        if (url.Scheme == Uri.UriSchemeFtp) return false;
        try
        {
            using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
            cts.CancelAfter(TimeSpan.FromSeconds(10));
            using var req = Request(url, null);
            req.Headers.Range = new RangeHeaderValue(0, 0);
            using var resp = await http.SendAsync(req, HttpCompletionOption.ResponseHeadersRead, cts.Token);
            return resp.IsSuccessStatusCode && IsHtml(resp);
        }
        catch (Exception e) when (e is HttpRequestException or OperationCanceledException or InvalidOperationException)
        {
            return false;
        }
    }

    /// <param name="headers">The site's cookies, referrer and user agent, when Goatload has them.</param>
    /// <param name="subfolders">For a folder listing: go into its subfolders too, up to <see cref="MaxDepth"/> down.</param>
    public static async Task<GrabPage> ScanAsync(HttpClient http, Uri url, RequestHeaders? headers, bool subfolders, CancellationToken ct)
    {
        if (ArchiveOrg.Item(url) is { } item)
        {
            var (json, _, _) = await FetchAsync(http, ArchiveOrg.MetadataUrl(item.Id), headers, ct);
            try { return ArchiveOrg.Parse(item.Id, item.Prefix, json, MaxFiles); }
            catch (System.Text.Json.JsonException) { throw new GrabException("archive.org sent something Goatload can't read. Try again in a moment."); }
        }

        var (html, isHtml, final) = await FetchAsync(http, url, headers, ct);
        if (!isHtml) throw new GrabException("That link is a file, not a page. Add it as a normal download instead.");
        var listing = PageLinks.IsListing(html);
        // A listing's own folder is the root its paths start from.
        var root = listing ? new Uri(final, "./") : final;
        var files = new List<PageLinks.Link>();
        var seen = new HashSet<string>();
        var pages = new Queue<(Uri Page, string Html, int Depth)>([(final, html, 0)]);
        var visited = new HashSet<string> { root.AbsoluteUri };
        var capped = false;
        while (pages.TryDequeue(out var p) && !capped)
        {
            var found = PageLinks.Parse(p.Page, root, p.Html, listing);
            foreach (var f in found.Files.Where(f => seen.Add(f.Url)))
            {
                if (files.Count == MaxFiles) { capped = true; break; }
                files.Add(f);
            }
            if (!subfolders || !listing || p.Depth >= MaxDepth) continue;
            foreach (var dir in found.Dirs.Where(d => visited.Add(d.AbsoluteUri)))
            {
                if (visited.Count > MaxPages) break;
                try
                {
                    var (sub, subHtml, subFinal) = await FetchAsync(http, dir, headers, ct);
                    if (subHtml && PageLinks.IsListing(sub)) pages.Enqueue((subFinal, sub, p.Depth + 1));
                }
                catch (GrabException) { } // a subfolder that won't open is left out; the rest still lists
            }
        }
        if (files.Count == 0)
            throw new GrabException("That page has no links to files. (Goatload reads the page's HTML; links a script adds later aren't there.)");

        var folderName = root.AbsolutePath.Split('/', StringSplitOptions.RemoveEmptyEntries)
            .Select(Uri.UnescapeDataString).LastOrDefault(s => !s.Contains('.') || listing) ?? root.Host;
        var title = PageLinks.Title(html) ?? root.AbsoluteUri;
        return new GrabPage(FileNames.Sanitize(folderName), title, [.. files.Select((f, i) => new GrabFile(i + 1, f.Url, f.Path, null))], capped);
    }

    /// <summary>
    /// What a command line or MCP grab takes. Extras only with <paramref name="extras"/>; then by number when
    /// <paramref name="indexes"/> are given, by type or category when <paramref name="only"/> is, else everything but junk.
    /// </summary>
    public static IReadOnlyList<GrabFile> Pick(IReadOnlyList<GrabFile> files, IReadOnlyList<string> only, IReadOnlyCollection<long> indexes, bool extras) =>
        [.. files.Where(f => (extras || !f.Extra)
            && (indexes.Count == 0 || indexes.Contains(f.Index))
            && (only.Count > 0 ? only.Any(o => Matches(f, o)) : indexes.Count > 0 || extras || !f.Junk))];

    /// <summary>".zip", "zip" or a category like "video".</summary>
    public static bool Matches(GrabFile f, string only)
    {
        var o = only.Trim().TrimStart('.');
        return string.Equals(f.Type, o, StringComparison.OrdinalIgnoreCase)
            || Enum.TryParse<Category>(o, ignoreCase: true, out var c) && !int.TryParse(o, out _) && Categorizer.For(f.Name) == c;
    }

    /// <summary>The folder and file name a grabbed file goes to: its subfolders kept, every part made safe, never above <paramref name="folder"/>.</summary>
    public static (string Dir, string Name) Target(string folder, GrabFile f)
    {
        var parts = f.Path.Split('/', StringSplitOptions.RemoveEmptyEntries).Select(FileNames.Sanitize).ToArray();
        return (Path.Combine([folder, .. parts[..^1]]), parts[^1]);
    }

    private static HttpRequestMessage Request(Uri url, RequestHeaders? headers)
    {
        var req = new HttpRequestMessage(HttpMethod.Get, url);
        if (headers?.Cookie is { Length: > 0 } c) req.Headers.TryAddWithoutValidation("Cookie", c);
        if (headers?.Referer is { Length: > 0 } r) req.Headers.TryAddWithoutValidation("Referer", r);
        req.Headers.TryAddWithoutValidation("User-Agent", headers?.UserAgent is { Length: > 0 } ua ? ua : Agent);
        return req;
    }

    private static bool IsHtml(HttpResponseMessage resp) =>
        resp.Content.Headers.ContentType?.MediaType is "text/html" or "application/xhtml+xml";

    /// <returns>The body as text, whether it's HTML, and the address it came from after redirects.</returns>
    private static async Task<(string Text, bool IsHtml, Uri Final)> FetchAsync(HttpClient http, Uri url, RequestHeaders? headers, CancellationToken ct)
    {
        using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        cts.CancelAfter(PageTimeout);
        try
        {
            using var req = Request(url, headers);
            using var resp = await http.SendAsync(req, HttpCompletionOption.ResponseHeadersRead, cts.Token);
            if (!resp.IsSuccessStatusCode) throw new GrabException($"The site answered {(int)resp.StatusCode} {resp.ReasonPhrase}.");
            var final = resp.RequestMessage?.RequestUri ?? url;
            if (!IsHtml(resp) && resp.Content.Headers.ContentType?.MediaType is not ("application/json" or "text/json")) return ("", false, final);

            await using var body = await resp.Content.ReadAsStreamAsync(cts.Token);
            using var ms = new MemoryStream();
            var buf = new byte[81920];
            int n;
            while ((n = await body.ReadAsync(buf, cts.Token)) > 0)
            {
                if (ms.Length + n > MaxBodyBytes) throw new GrabException("That page is too big to read (over 32 MB).");
                ms.Write(buf, 0, n);
            }
            Encoding enc;
            try { enc = resp.Content.Headers.ContentType?.CharSet is { Length: > 0 } cs ? Encoding.GetEncoding(cs.Trim('"')) : Encoding.UTF8; }
            catch (ArgumentException) { enc = Encoding.UTF8; }
            return (enc.GetString(ms.GetBuffer(), 0, (int)ms.Length), IsHtml(resp), final);
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            throw new GrabException("The page took too long to answer.");
        }
        catch (HttpRequestException e)
        {
            throw new GrabException("Couldn't reach the page: " + e.Message);
        }
    }
}
