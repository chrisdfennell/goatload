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
            return JsonSerializer.Deserialize<Settings>(File.ReadAllBytes(FilePath), Json) ?? new Settings();
        }
        catch (JsonException)
        {
            // Half-written file (power loss): keep the bad bytes for a look, start with defaults.
            File.Copy(FilePath, Path.Combine(dataDir, "settings.bad.json"), overwrite: true);
            return new Settings();
        }
    }

    public void Save(Settings s)
    {
        Directory.CreateDirectory(dataDir);
        var tmp = FilePath + ".tmp";
        File.WriteAllBytes(tmp, JsonSerializer.SerializeToUtf8Bytes(s, Json));
        File.Move(tmp, FilePath, overwrite: true);
    }
}
