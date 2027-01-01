using Goatload.Core.Files;
using Goatload.Core.Store;

namespace Goatload.Core.Downloads;

/// <param name="Ending">The file's real ending (".zip"), or null when nobody knows it.</param>
/// <param name="WithEnding">The typed name with that ending.</param>
public sealed record EndingQuestion(string? Ending, string WithEnding);

/// <summary>
/// Which name a download gets: the server's own, then a real file name from the browser, then the address (after
/// redirects first). What the browser has without an extension can be a page's title or a link's text: last resort.
/// </summary>
public static class NamePicker
{
    public static string Pick(ProbeResult probe, Uri url, string? browser, string? browserType)
    {
        var final = FileNames.FromUrl(probe.FinalUrl ?? url);
        var first = FileNames.FromUrl(url);
        var name = probe.FileName
            ?? (Settled(browser) ? browser! : FileNames.HasExtension(final) ? final : FileNames.HasExtension(first) ? first : browser ?? final);
        name = FileNames.Sanitize(name);
        return !FileNames.HasExtension(name) && (FileTypes.FromContentType(probe.ContentType) ?? FileTypes.FromContentType(browserType)) is { } ext
            ? FileNames.Sanitize(name + ext)
            : name;
    }

    /// <summary>The browser already has a real file name: no need to ask the site.</summary>
    public static bool Settled(string? browser) => browser != null && FileNames.HasExtension(browser);

    /// <summary>A typed name without an extension gets the real one's.</summary>
    public static string WithExtensionOf(string typed, string real) =>
        FileNames.HasExtension(typed) || !FileNames.HasExtension(real) ? typed : FileNames.Sanitize(typed + FileNames.Extension(real));

    /// <summary>What to ask before a typed name without an ending is used; null when there's nothing to ask.</summary>
    public static EndingQuestion? EndingQuestion(string typed, string real) =>
        typed == real || FileNames.HasExtension(typed) ? null
        : FileNames.HasExtension(real) ? new(FileNames.Extension(real), WithExtensionOf(typed, real))
        : new(null, typed);

    /// <summary>Asks the site, then picks. Never throws: without an answer the address or the browser's name has to do.</summary>
    /// <param name="finalUrl">Where the browser already was redirected to, if it was: asked instead of url.</param>
    public static async Task<string> AskAsync(HttpClient http, Uri url, TimeSpan timeout, string? browser = null, string? browserType = null,
        RequestHeaders? headers = null, Uri? finalUrl = null)
    {
        var probe = await Probe.GetAsync(http, finalUrl ?? url, headers, CancellationToken.None, timeout);
        return Pick(probe with { FinalUrl = probe.FinalUrl ?? finalUrl }, url, browser, browserType);
    }

    /// <summary>Names for links added by hand, a few at a time, in the same order.</summary>
    public static async Task<IReadOnlyList<string>> AskAllAsync(HttpClient http, IReadOnlyList<Uri> urls)
    {
        var names = new string[urls.Count];
        await Parallel.ForEachAsync(Enumerable.Range(0, urls.Count), new ParallelOptions { MaxDegreeOfParallelism = 8 },
            async (i, _) => names[i] = await AskAsync(http, urls[i], TimeSpan.FromSeconds(5)));
        return names;
    }
}
