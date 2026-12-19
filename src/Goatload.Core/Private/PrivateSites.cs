using System.Globalization;

namespace Goatload.Core.Private;

public static class PrivateSites
{
    private static readonly IdnMapping Idn = new() { UseStd3AsciiRules = true }; // letters, digits, hyphens only

    public static string? Normalize(string entry)
    {
        var s = entry.Trim();
        var i = s.IndexOf("://", StringComparison.Ordinal);
        if (i >= 0) s = s[(i + 3)..];
        s = s.Split('/', '?', '#')[0];
        s = s[(s.LastIndexOf('@') + 1)..]; // drop user:pass@
        s = s.Split(':')[0]; // shortcut: IPv6 literals are not supported, nobody lists those
        s = s.ToLowerInvariant().Trim('.');
        if (s.StartsWith("*.")) s = s[2..];
        if (s.StartsWith("www.")) s = s[4..];
        if (s.Length == 0 || s.Any(char.IsWhiteSpace)) return null;
        try
        {
            var ascii = Idn.GetAscii(s);
            return Uri.CheckHostName(ascii) == UriHostNameType.Dns && ascii.Contains('.') ? ascii : null;
        }
        catch (ArgumentException) { return null; }
    }

    /// <summary>A sites box, one per line: normalized, de-duplicated sites and the 1-based numbers of lines that aren't sites. Blank lines are skipped.</summary>
    public static (List<string> Sites, List<int> Bad) ParseLines(string text)
    {
        var lines = text.Split('\n');
        List<string> sites = [];
        List<int> bad = [];
        for (var i = 0; i < lines.Length; i++)
        {
            if (lines[i].Trim().Length == 0) continue;
            if (Normalize(lines[i]) is not { } site) bad.Add(i + 1);
            else if (!sites.Contains(site)) sites.Add(site);
        }
        return (sites, bad);
    }

    public static bool Matches(Uri? url, IReadOnlyList<string> normalizedSites)
    {
        if (url is null || !url.IsAbsoluteUri) return false;
        var host = url.IdnHost.ToLowerInvariant().TrimEnd('.');
        return normalizedSites.Any(site => host == site || host.EndsWith("." + site, StringComparison.Ordinal));
    }

    public static bool AnyMatches(IReadOnlyList<string> sites, params Uri?[] urls) => urls.Any(u => Matches(u, sites));
}
