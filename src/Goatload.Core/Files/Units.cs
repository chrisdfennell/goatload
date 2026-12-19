using System.Globalization;

namespace Goatload.Core.Files;

public static class Units
{
    private static readonly string[] Names = ["KB", "MB", "GB", "TB", "PB"];

    public static string Size(long bytes)
    {
        if (bytes < 1024) return bytes.ToString(CultureInfo.InvariantCulture) + " B";
        double v = bytes;
        var i = -1;
        while (v >= 1024 && i < Names.Length - 1) { v /= 1024; i++; }
        return v.ToString("0.0", CultureInfo.InvariantCulture) + " " + Names[i];
    }

    public static string Speed(long bytesPerSec) => Size(Math.Max(0, bytesPerSec)) + "/s";

    public static string Transfer(long down, long up) =>
        $"\u2193 {Size(down)}  \u2191 {Size(up)}  ratio " +
        (down > 0 ? ((double)up / down).ToString("0.00", CultureInfo.InvariantCulture) : "--");

    public static string Eta(long remainingBytes, long bytesPerSec)
    {
        if (bytesPerSec <= 0 || remainingBytes < 0) return "--";
        var s = (long)Math.Ceiling((double)remainingBytes / bytesPerSec);
        if (s < 60) return s + "s";
        if (s < 3600) return s / 60 + "m";
        if (s < 86400) return $"{s / 3600}h {s % 3600 / 60}m";
        return $"{s / 86400}d {s % 86400 / 3600}h";
    }
}
