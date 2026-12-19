using System.Text.Json;
using System.Text.Json.Serialization;

namespace Goatload.Core;

public sealed class SettingsStore(string dataDir)
{
    private static readonly JsonSerializerOptions Json = new()
    {
        WriteIndented = true,
        Converters = { new JsonStringEnumConverter() },
    };

    private string FilePath => Path.Combine(dataDir, "settings.json");

    public Settings Load()
    {
        if (!File.Exists(FilePath)) return new Settings();
        try
        {
            return Repair(JsonSerializer.Deserialize<Settings>(File.ReadAllBytes(FilePath), Json) ?? new Settings());
        }
        catch (JsonException)
        {
            // Half-written file (power loss): keep the bad bytes for a look, start with defaults.
            File.Copy(FilePath, Path.Combine(dataDir, "settings.bad.json"), overwrite: true);
            return new Settings();
        }
    }

    /// <summary>A hand-edited file must not stop the app (aria2 refuses to start with, say, split=0).</summary>
    private static Settings Repair(Settings s)
    {
        var d = new Settings();
        return s with
        {
            DownloadRoot = !string.IsNullOrWhiteSpace(s.DownloadRoot) && Path.IsPathFullyQualified(s.DownloadRoot) ? s.DownloadRoot : d.DownloadRoot,
            CategoryFolders = s.CategoryFolders is null ? d.CategoryFolders : s.CategoryFolders,
            Connections = Math.Clamp(s.Connections, 1, 16),
            MaxConcurrent = Math.Clamp(s.MaxConcurrent, 1, 10),
            SpeedLimitKBps = Math.Max(0, s.SpeedLimitKBps),
            MinCatchBytes = Math.Max(0, s.MinCatchBytes),
            ExcludedExts = s.ExcludedExts is null ? [] : s.ExcludedExts,
            Theme = s.Theme is "Dusk" or "Hayloft" ? s.Theme : d.Theme,
        };
    }

    public void Save(Settings s)
    {
        Directory.CreateDirectory(dataDir);
        var tmp = FilePath + ".tmp";
        File.WriteAllBytes(tmp, JsonSerializer.SerializeToUtf8Bytes(s, Json));
        File.Move(tmp, FilePath, overwrite: true);
    }
}
