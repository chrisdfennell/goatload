using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.Win32;

namespace Goatload.Core.Setup;

/// <summary>Tells Edge and Chrome (per user) where the native messaging host is and which extensions may use it.</summary>
public static partial class NativeHostRegistration
{
    public const string HostName = "com.goatload.host";
    private static readonly string[] BrowserKeys =
    [
        @"Software\Microsoft\Edge\NativeMessagingHosts\" + HostName,
        @"Software\Google\Chrome\NativeMessagingHosts\" + HostName,
    ];

    [GeneratedRegex("^[a-p]{32}$")]
    private static partial Regex ExtensionId();

    public static void Register(RegistryKey hkcu, string exePath, string manifestDir, IEnumerable<string> chromiumIds)
    {
        var ids = chromiumIds.ToList();
        if (ids.Count == 0 || ids.Any(id => !ExtensionId().IsMatch(id)))
            throw new ArgumentException("extension IDs are 32 letters a-p", nameof(chromiumIds));

        Directory.CreateDirectory(manifestDir);
        var manifestPath = Path.Combine(manifestDir, HostName + ".json");
        var manifest = new Dictionary<string, object>
        {
            ["name"] = HostName,
            ["description"] = "Goatload",
            ["path"] = exePath,
            ["type"] = "stdio",
            ["allowed_origins"] = ids.Select(id => $"chrome-extension://{id}/").ToArray(),
        };
        File.WriteAllText(manifestPath, JsonSerializer.Serialize(manifest, new JsonSerializerOptions { WriteIndented = true }));

        foreach (var key in BrowserKeys)
        {
            using var k = hkcu.CreateSubKey(key);
            k.SetValue(null, manifestPath);
        }
    }

    public static void Unregister(RegistryKey hkcu, string manifestDir)
    {
        foreach (var key in BrowserKeys) hkcu.DeleteSubKeyTree(key, throwOnMissingSubKey: false);
        var manifestPath = Path.Combine(manifestDir, HostName + ".json");
        if (File.Exists(manifestPath)) File.Delete(manifestPath);
    }
}
