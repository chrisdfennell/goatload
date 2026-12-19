using System.Globalization;
using Goatload.Core.Files;

namespace Goatload.Core.Commands;

/// <param name="Property">The <see cref="Settings"/> property it reads and writes.</param>
public sealed record SettingKey(string Key, string Property, string Help, Func<Settings, string> Get, Func<Settings, string, Settings> Set);

/// <summary>Every setting of the Settings window as a key and a text value, with that window's checks.</summary>
public static class SettingKeys
{
    private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

    public static readonly IReadOnlyList<SettingKey> All =
    [
        new("download-root", nameof(Settings.DownloadRoot), "Where downloads go; category folders are inside it unless they're full paths.",
            s => s.DownloadRoot,
            (s, v) => s with { DownloadRoot = Path.IsPathFullyQualified(v.Trim()) ? v.Trim() : throw Bad("The download root needs a full path, like D:\\Downloads\\Goatload.") }),
        .. Enum.GetValues<Category>().Select(c => new SettingKey("folder-" + c.ToString().ToLowerInvariant(), nameof(Settings.CategoryFolders),
            $"The {c} folder: a name inside the download root, or a full path. Empty puts it back.",
            s => s.CategoryFolders.GetValueOrDefault(c, c.ToString()),
            (s, v) => s with { CategoryFolders = new(s.CategoryFolders) { [c] = string.IsNullOrWhiteSpace(v) ? c.ToString() : v.Trim() } })),
        new("connections", nameof(Settings.Connections), "Connections per file, 1 to 16.",
            s => s.Connections.ToString(Inv), (s, v) => s with { Connections = Int(v, 1, 16, "Connections per file") }),
        new("max-concurrent", nameof(Settings.MaxConcurrent), "Downloads at once, 1 to 10.",
            s => s.MaxConcurrent.ToString(Inv), (s, v) => s with { MaxConcurrent = Int(v, 1, 10, "Downloads at once") }),
        new("speed-limit", nameof(Settings.SpeedLimitKBps), "Total speed limit in KB/s; 0 is no limit.",
            s => s.SpeedLimitKBps.ToString(Inv), (s, v) => s with { SpeedLimitKBps = Int(v, 0, 10_000_000, "Speed limit") }),
        new("min-catch-mb", nameof(Settings.MinCatchBytes), "The browser extension skips files under this many MB; 0 catches everything.",
            s => (s.MinCatchBytes / 1048576.0).ToString("0.##", Inv),
            (s, v) => s with
            {
                MinCatchBytes = double.TryParse(v.Trim(), NumberStyles.Float, Inv, out var mb) && mb >= 0 && mb < 1e9
                    ? (long)(mb * 1048576) : throw Bad("Skip-under size must be a number of MB (0 catches everything)."),
            }),
        new("excluded-types", nameof(Settings.ExcludedExts), "File types the extension never catches, like: pdf, txt, jpg.",
            s => string.Join(", ", s.ExcludedExts), (s, v) => s with { ExcludedExts = Settings.ParseTypeList(v) }),
        new("catch-box", nameof(Settings.ShowCatchBox), "Show the catch box for browser downloads (off: start right away). on or off.",
            s => OnOff(s.ShowCatchBox), (s, v) => s with { ShowCatchBox = Switch(v) }),
        new("start-with-windows", nameof(Settings.StartWithWindows), "Start with Windows, in the tray. on or off.",
            s => OnOff(s.StartWithWindows), (s, v) => s with { StartWithWindows = Switch(v) }),
        new("theme", nameof(Settings.Theme), "Dusk (dark) or Hayloft (light).",
            s => s.Theme,
            (s, v) => s with
            {
                Theme = new[] { "Dusk", "Hayloft" }.FirstOrDefault(t => t.Equals(v.Trim(), StringComparison.OrdinalIgnoreCase)) ?? throw Bad("The theme is Dusk or Hayloft."),
            }),
        new("seed-ratio", nameof(Settings.SeedRatio), "Seed torrents until this upload ratio (0.1 to 100), or off to stop when finished.",
            s => s.SeedRatio is { } r ? r.ToString("0.0##", Inv) : "off",
            (s, v) => s with
            {
                SeedRatio = Args.Bool(v) == false ? null
                    : double.TryParse(v.Trim(), NumberStyles.Float, Inv, out var r) && r >= 0.1 && r <= 100 ? r
                    : throw Bad("Seed ratio must be a number from 0.1 to 100, like 1.0, or off."),
            }),
        new("bt-port", nameof(Settings.BtPort), "BitTorrent port, 1024 to 65535. A new port restarts the download engine.",
            s => s.BtPort.ToString(Inv), (s, v) => s with { BtPort = Int(v, 1024, 65535, "BitTorrent port") }),
    ];

    public static readonly IReadOnlyList<string> Names = [.. All.Select(k => k.Key)];

    public static SettingKey? Find(string key) => All.FirstOrDefault(k => k.Key.Equals(key, StringComparison.OrdinalIgnoreCase));

    private static string OnOff(bool b) => b ? "on" : "off";

    private static bool Switch(string v) => Args.Bool(v) ?? throw Bad("Use on or off.");

    private static int Int(string v, int min, int max, string what) =>
        int.TryParse(v.Trim(), NumberStyles.Integer, Inv, out var n) && n >= min && n <= max ? n
            : throw Bad($"{what} must be a whole number from {min} to {max}.");

    private static CommandException Bad(string message) => new(CommandError.Usage, message);
}
