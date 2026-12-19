using System.Text;
using Goatload.Core.Store;

namespace Goatload.Core.Video;

public static class NetscapeCookies
{
    public static string Format(IEnumerable<BrowserCookie> cookies)
    {
        var sb = new StringBuilder("# Netscape HTTP Cookie File\n");
        foreach (var c in cookies)
        {
            // A tab or line break would let a value forge extra cookie lines.
            if (new[] { c.Domain, c.Path, c.Name, c.Value }.Any(f => f.AsSpan().IndexOfAny('\t', '\r', '\n') >= 0)) continue;
            var domain = c.HostOnly || c.Domain.StartsWith('.') ? c.Domain : "." + c.Domain;
            sb.Append(domain).Append('\t')
              .Append(c.HostOnly ? "FALSE" : "TRUE").Append('\t')
              .Append(c.Path).Append('\t')
              .Append(c.Secure ? "TRUE" : "FALSE").Append('\t')
              .Append(c.Expires ?? 0).Append('\t')
              .Append(c.Name).Append('\t')
              .Append(c.Value).Append('\n');
        }
        return sb.ToString();
    }
}
