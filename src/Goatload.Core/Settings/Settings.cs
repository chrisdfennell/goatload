using Goatload.Core.Files;

namespace Goatload.Core;

public sealed record Settings
{
    public string DownloadRoot { get; init; } = Path.Combine(KnownFolders.Downloads(), "Goatload");
    /// <summary>Per-category folder: relative to DownloadRoot unless rooted.</summary>
    public Dictionary<Category, string> CategoryFolders { get; init; } =
        Enum.GetValues<Category>().ToDictionary(c => c, c => c.ToString());
    public int Connections { get; init; } = 16;
    public int MaxConcurrent { get; init; } = 3;
    /// <summary>0 = no limit.</summary>
    public int SpeedLimitKBps { get; init; } = 0;
    public long MinCatchBytes { get; init; } = 1_048_576;
    public List<string> ExcludedExts { get; init; } = [];
    public bool ShowCatchBox { get; init; } = true;
    public bool StartWithWindows { get; init; } = false;
    /// <summary>"Dusk" (dark) or "Hayloft" (light).</summary>
    public string Theme { get; init; } = "Dusk";
    /// <summary>Ratio to seed to; null = stop when finished.</summary>
    public double? SeedRatio { get; init; } = 1.0;
    /// <summary>BitTorrent and DHT listen port, fixed so it can be forwarded.</summary>
    public int BtPort { get; init; } = 51881;
    /// <summary>Last successful <c>yt-dlp -U</c> of the bundled copy.</summary>
    public DateTimeOffset? YtDlpLastUpdate { get; init; }
    /// <summary>The first-run setup was finished or closed; missing in older files, so it shows once.</summary>
    public bool FirstRunDone { get; init; }

    /// <summary>"PDF, .txt  jpg" -> ["pdf", "txt", "jpg"]: lower-case, no dots, no repeats.</summary>
    public static List<string> ParseTypeList(string text) =>
        text.Split([',', ' ', ';'], StringSplitOptions.RemoveEmptyEntries)
            .Select(t => t.Trim().TrimStart('.').ToLowerInvariant())
            .Where(t => t.Length > 0)
            .Distinct()
            .ToList();

    public string FolderFor(Category c)
    {
        var f = CategoryFolders.TryGetValue(c, out var v) && !string.IsNullOrWhiteSpace(v) ? v : c.ToString();
        return Path.IsPathRooted(f) ? f : Path.Combine(DownloadRoot, f);
    }
}
