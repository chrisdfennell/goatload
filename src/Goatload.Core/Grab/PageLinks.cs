using System.Net;
using System.Text.RegularExpressions;
using Goatload.Core.Files;

namespace Goatload.Core.Grab;

/// <summary>The file links in a page's HTML. No JavaScript runs: what the HTML links to is what there is.</summary>
public static partial class PageLinks
{
    public sealed record Link(string Url, string Path);
    public sealed record Found(List<Link> Files, List<Uri> Dirs);

    /// <summary>Links to pages, not files (a server can still send a download from one; those aren't guessed at).</summary>
    private static readonly HashSet<string> PageTypes = new(StringComparer.OrdinalIgnoreCase)
        { ".html", ".htm", ".xhtml", ".shtml", ".php", ".asp", ".aspx", ".jsp", ".cgi" };

    [GeneratedRegex("""<a\s[^>]*?\bhref\s*=\s*(?:"([^"]*)"|'([^']*)'|([^\s>"']+))""", RegexOptions.IgnoreCase)]
    private static partial Regex Href();

    [GeneratedRegex(@"<title[^>]*>(.*?)</title>", RegexOptions.IgnoreCase | RegexOptions.Singleline)]
    private static partial Regex TitleTag();

    [GeneratedRegex(@"<(title|h1)[^>]*>\s*Index of\b", RegexOptions.IgnoreCase)]
    private static partial Regex IndexOf();

    /// <summary>An Apache, nginx or IIS style folder listing ("Index of /...").</summary>
    public static bool IsListing(string html) => IndexOf().IsMatch(html);

    public static string? Title(string html) =>
        TitleTag().Match(html) is { Success: true } m && WebUtility.HtmlDecode(m.Groups[1].Value).Trim() is { Length: > 0 } t ? t : null;

    /// <param name="page">The page the HTML came from (after redirects): links resolve against it.</param>
    /// <param name="root">The folder the grab started in: a listing's paths are relative to it.</param>
    /// <param name="listing">A folder listing: every entry under the page is a file (an .html one too), and its subfolders are found.</param>
    public static Found Parse(Uri page, Uri root, string html, bool listing)
    {
        var found = new Found([], []);
        var seen = new HashSet<string>();
        foreach (Match m in Href().Matches(html))
        {
            var raw = WebUtility.HtmlDecode(m.Groups[1].Success ? m.Groups[1].Value : m.Groups[2].Success ? m.Groups[2].Value : m.Groups[3].Value).Trim();
            if (raw.Length == 0 || raw.StartsWith('#') || !Uri.TryCreate(page, raw, out var u)) continue;
            if (u.Scheme != Uri.UriSchemeHttp && u.Scheme != Uri.UriSchemeHttps && u.Scheme != Uri.UriSchemeFtp) continue;
            u = new UriBuilder(u) { Fragment = "" }.Uri;
            if (!seen.Add(u.AbsoluteUri)) continue;

            if (listing)
            {
                // Only what's inside this folder: not the parent, not ?C=N;O=D sort links, not the footer's links elsewhere.
                if (u.Query.Length > 0 || !SameSite(u, page) || !u.AbsolutePath.StartsWith(page.AbsolutePath, StringComparison.Ordinal)
                    || u.AbsolutePath.Length == page.AbsolutePath.Length) continue;
                if (u.AbsolutePath.EndsWith('/')) found.Dirs.Add(u);
                else found.Files.Add(new Link(u.AbsoluteUri, Relative(root, u)));
                continue;
            }

            var name = FileNames.FromUrl(u);
            var ext = FileNames.Extension(name);
            // ".2" in /wiki/Version_1.2 isn't a file type: a real one has a letter in it.
            if (u.AbsolutePath.EndsWith('/') || ext.Length < 2 || PageTypes.Contains(ext) || !ext.Any(char.IsLetter)) continue;
            found.Files.Add(new Link(u.AbsoluteUri, name));
        }
        return found;
    }

    private static bool SameSite(Uri a, Uri b) => a.Scheme == b.Scheme && string.Equals(a.Authority, b.Authority, StringComparison.OrdinalIgnoreCase);

    /// <summary>"/pub/images/moon/crater%20a.png" under "/pub/images/" -> "moon/crater a.png".</summary>
    private static string Relative(Uri root, Uri u)
    {
        var rel = u.AbsolutePath.StartsWith(root.AbsolutePath, StringComparison.Ordinal) ? u.AbsolutePath[root.AbsolutePath.Length..] : u.AbsolutePath;
        return string.Join('/', rel.Split('/', StringSplitOptions.RemoveEmptyEntries).Select(Uri.UnescapeDataString));
    }
}
