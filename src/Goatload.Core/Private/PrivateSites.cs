using System.Globalization;

namespace Goatload.Core.Private;

public static class PrivateSites
{
    private static readonly IdnMapping Idn = new();

    public static string? Normalize(string entry)
    {
        var s = entry.Trim();
        var i = s.IndexOf("://", StringComparison.Ordinal);
        if (i >= 0) s = s[(i + 3)..];
        s = s.Split('/', '?', '#')[0];
        s = s.Split(':')[0]; // shortcut: IPv6 literals are not supported, nobody lists those
        s = s.ToLowerInvariant().Trim('.');
        if (s.StartsWith("*.")) s = s[2..];
        if (s.StartsWith("www.")) s = s[4..];
        if (s.Length == 0 || s.Any(char.IsWhiteSpace)) return null;
        try { return Idn.GetAscii(s); }
        catch (ArgumentException) { return null; }
    }

    public static bool Matches(Uri? url, IReadOnlyList<string> normalizedSites)
    {
        if (url is null || !url.IsAbsoluteUri) return false;
        var host = url.IdnHost.ToLowerInvariant();
        return normalizedSites.Any(site => host == site || host.EndsWith("." + site, StringComparison.Ordinal));
    }

    public static bool AnyMatches(IReadOnlyList<string> sites, params Uri?[] urls) => urls.Any(u => Matches(u, sites));
}
