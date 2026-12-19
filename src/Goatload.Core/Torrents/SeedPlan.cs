using System.Globalization;

namespace Goatload.Core.Torrents;

public static class SeedPlan
{
    /// <summary>
    /// aria2 forgets what was uploaded before a restart, and its seed-ratio 0.0 means "seed forever",
    /// so hand it only the ratio still owed; null = fully paid, don't seed and don't re-add.
    /// </summary>
    public static IReadOnlyDictionary<string, string>? OptionsFor(double? target, long uploaded, long size)
    {
        if (target == null) return new Dictionary<string, string> { ["seed-time"] = "0" };
        var owed = size <= 0 ? target.Value : target.Value - (double)uploaded / size;
        if (owed <= 0.001) return null;
        return new Dictionary<string, string> { ["seed-ratio"] = owed.ToString("0.###", CultureInfo.InvariantCulture) };
    }
}
