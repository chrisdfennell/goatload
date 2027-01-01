using System.Text;

namespace Goatload.Core.Files;

/// <summary>
/// The file name in a Content-Disposition header. Read by hand: .NET drops the whole header when a server sends a name
/// with spaces and no quotes, and plenty do.
/// </summary>
public static class ContentDisposition
{
    /// <returns>A safe file name without folders (filename* before filename), or null when the header has none.</returns>
    public static string? FileName(string? header)
    {
        if (string.IsNullOrEmpty(header)) return null;
        string? plain = null, star = null;
        foreach (var part in Parts(header).Skip(1))
        {
            var eq = part.IndexOf('=');
            if (eq < 0) continue;
            var key = part[..eq].Trim();
            var value = Unquote(part[(eq + 1)..].Trim());
            if (key.Equals("filename*", StringComparison.OrdinalIgnoreCase)) star ??= Decode(value);
            else if (key.Equals("filename", StringComparison.OrdinalIgnoreCase)) plain ??= value;
        }
        return Safe(star) ?? Safe(Utf8(plain));
    }

    /// <summary>Many servers send plain UTF-8 here; .NET hands header bytes over as Latin-1.</summary>
    private static string? Utf8(string? s)
    {
        if (s == null || s.All(char.IsAscii) || s.Any(c => c > 0xFF)) return s;
        try { return new UTF8Encoding(false, throwOnInvalidBytes: true).GetString(Encoding.Latin1.GetBytes(s)); }
        catch (DecoderFallbackException) { return s; } // it really was Latin-1
    }

    private static string? Safe(string? name)
    {
        name = name?.Split('/', '\\').Last();
        return string.IsNullOrWhiteSpace(name) ? null : FileNames.Sanitize(name);
    }

    /// <summary>Splits at ";" outside quotes.</summary>
    private static IEnumerable<string> Parts(string s)
    {
        var start = 0;
        var quoted = false;
        for (var i = 0; i < s.Length; i++)
        {
            if (quoted && s[i] == '\\') i++;
            else if (s[i] == '"') quoted = !quoted;
            else if (s[i] == ';' && !quoted) { yield return s[start..i]; start = i + 1; }
        }
        yield return s[start..];
    }

    private static string Unquote(string v)
    {
        if (v.Length < 2 || v[0] != '"' || v[^1] != '"') return v;
        var sb = new StringBuilder(v.Length);
        for (var i = 1; i < v.Length - 1; i++)
        {
            // Only \" and \\ are escapes here; a lone backslash belongs to a path some servers send.
            if (v[i] == '\\' && i + 1 < v.Length - 1 && (v[i + 1] is '"' or '\\')) i++;
            sb.Append(v[i]);
        }
        return sb.ToString();
    }

    /// <summary>charset'language'percent-encoded.</summary>
    private static string? Decode(string v)
    {
        var parts = v.Split('\'', 3);
        if (parts.Length < 3) return null;
        if (!parts[0].Equals("iso-8859-1", StringComparison.OrdinalIgnoreCase)) return Uri.UnescapeDataString(parts[2]);
        var sb = new StringBuilder();
        for (var i = 0; i < parts[2].Length; i++)
            sb.Append(parts[2][i] == '%' && Uri.IsHexEncoding(parts[2], i) ? (char)Convert.ToByte(parts[2].Substring((i += 2) - 1, 2), 16) : parts[2][i]);
        return sb.ToString();
    }
}
