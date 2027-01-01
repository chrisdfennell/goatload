using System.Text;

namespace Goatload.Core.Files;

public static class FileNames
{
    private const int MaxLength = 200;
    private static readonly string[] DoubleExts = [".tar.gz", ".tar.bz2", ".tar.xz", ".tar.zst"];
    private static readonly HashSet<string> Devices = new(StringComparer.OrdinalIgnoreCase)
    {
        "CON", "PRN", "AUX", "NUL",
        "COM1", "COM2", "COM3", "COM4", "COM5", "COM6", "COM7", "COM8", "COM9",
        "LPT1", "LPT2", "LPT3", "LPT4", "LPT5", "LPT6", "LPT7", "LPT8", "LPT9",
    };

    /// <summary>Makes any string safe as a single Windows file name (no folders, no device names).</summary>
    public static string Sanitize(string? name)
    {
        if (string.IsNullOrEmpty(name)) return "download";
        var sb = new StringBuilder(name.Length);
        foreach (var ch in name)
        {
            if (ch < 0x20 || ch == 0x7f) continue;
            sb.Append(ch is '<' or '>' or ':' or '"' or '/' or '\\' or '|' or '?' or '*' ? '_' : ch);
        }
        var s = sb.ToString().Trim(' ', '.');
        if (s.Length == 0) return "download";

        var dot = s.IndexOf('.');
        if (Devices.Contains(dot < 0 ? s : s[..dot])) s = "_" + s;

        if (s.Length > MaxLength)
        {
            var ext = Extension(s);
            if (ext.Length > 20) ext = "";
            var cut = MaxLength - ext.Length;
            if (char.IsLowSurrogate(s[cut])) cut--; // don't split a surrogate pair
            s = s[..cut].TrimEnd(' ', '.') + ext;
        }
        return s;
    }

    public static string FromUrl(Uri url)
    {
        var last = url.AbsolutePath.Split('/', StringSplitOptions.RemoveEmptyEntries).LastOrDefault();
        return last == null ? "download" : Sanitize(Uri.UnescapeDataString(last));
    }

    /// <summary>The extension including the dot; ".tar.gz"-style doubles count as one.</summary>
    public static string Extension(string fileName)
    {
        foreach (var d in DoubleExts)
            if (fileName.Length > d.Length && fileName.EndsWith(d, StringComparison.OrdinalIgnoreCase))
                return fileName[^d.Length..];
        return Path.GetExtension(fileName);
    }

    /// <summary>
    /// Whether the name really ends in an extension: letters and digits with at least one letter (or a split archive's
    /// ".001"). "Pack_1.1" and "Dr. Goat" have none.
    /// </summary>
    public static bool HasExtension(string fileName)
    {
        var dot = fileName.LastIndexOf('.');
        var ext = fileName[(dot + 1)..];
        return dot > 0 && ext.Length is > 0 and <= 16 && ext.All(char.IsAsciiLetterOrDigit)
            && (ext.Any(char.IsAsciiLetter) || ext.Length == 3 && ext[0] == '0');
    }

    /// <summary>
    /// Returns fileName, or "stem (n).ext" when the name is taken on disk (file, folder or aria2 control file)
    /// or reserved by another download that hasn't written its file yet. Never overwrite.
    /// </summary>
    public static string Unique(string dir, string fileName, IReadOnlySet<string> reservedFullPaths)
    {
        var ext = HasExtension(fileName) ? Extension(fileName) : "";
        var stem = fileName[..^ext.Length];
        for (var n = 1; ; n++)
        {
            var candidate = n == 1 ? fileName : $"{stem} ({n}){ext}";
            var full = Path.Combine(dir, candidate);
            if (File.Exists(full) || File.Exists(full + ".aria2") || Directory.Exists(full)) continue;
            if (reservedFullPaths.Any(r => string.Equals(r, full, StringComparison.OrdinalIgnoreCase))) continue;
            return candidate;
        }
    }
}
