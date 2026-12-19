using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.Win32;

namespace Goatload.Core.Setup;

/// <summary>Tells Edge, Chrome and Firefox (per user) where the native messaging host is and which extensions may use it.</summary>
public static partial class NativeHostRegistration
{
    public const string HostName = "com.goatload.host";
    public const string FirefoxManifestName = HostName + ".firefox.json";
    private static readonly string[] ChromiumKeys =
    [
        @"Software\Microsoft\Edge\NativeMessagingHosts\" + HostName,
        @"Software\Google\Chrome\NativeMessagingHosts\" + HostName,
    ];
    private const string FirefoxKey = @"Software\Mozilla\NativeMessagingHosts\" + HostName;

    [GeneratedRegex("^[a-p]{32}$")]
    private static partial Regex ChromiumId();

    public static bool IsChromiumId(string id) => ChromiumId().IsMatch(id);

    // Firefox add-on IDs are email-like or a {GUID}.
    [GeneratedRegex(@"^([a-zA-Z0-9._-]+@[a-zA-Z0-9._-]+|\{[0-9a-fA-F-]{36}\})$")]
    private static partial Regex GeckoId();

    /// <summary>True when a browser started this exe as the native host: Chromium passes the caller's origin,
    /// Firefox the path of our Firefox manifest and the add-on ID; neither can pass a flag.</summary>
    public static bool IsBrowserLaunch(string[] args) =>
        args.Length > 0 && (args[0].StartsWith("chrome-extension://", StringComparison.OrdinalIgnoreCase) || args[0] == "--native-host"
            || (args.Length >= 2 && Path.GetFileName(args[0]).Equals(FirefoxManifestName, StringComparison.OrdinalIgnoreCase)));

    /// <summary>
    /// ids: Chromium IDs (32 letters a-p; at least one) and Firefox add-on IDs, told apart by their form. Chromium
    /// gets one manifest with allowed_origins; Firefox, which rejects that field, a separate one with allowed_extensions.
    /// </summary>
    public static void Register(RegistryKey hkcu, string exePath, string manifestDir, IEnumerable<string> ids)
    {
        var all = ids.ToList();
        var chromium = all.Where(id => ChromiumId().IsMatch(id)).ToList();
        var gecko = all.Where(id => GeckoId().IsMatch(id)).ToList();
        if (chromium.Count == 0 || chromium.Count + gecko.Count != all.Count)
            throw new ArgumentException("extension IDs are 32 letters a-p (Chromium) or name@domain (Firefox), with at least one Chromium ID", nameof(ids));

        Directory.CreateDirectory(manifestDir);
        var manifestPath = Path.Combine(manifestDir, HostName + ".json");
        WriteManifest(manifestPath, exePath, "allowed_origins", chromium.Select(id => $"chrome-extension://{id}/"));
        foreach (var key in ChromiumKeys)
        {
            using var k = hkcu.CreateSubKey(key);
            k.SetValue(null, manifestPath);
        }

        var firefoxPath = Path.Combine(manifestDir, FirefoxManifestName);
        if (gecko.Count == 0)
        {
            RemoveFirefox(hkcu, manifestDir);
            return;
        }
        WriteManifest(firefoxPath, exePath, "allowed_extensions", gecko);
        using (var k = hkcu.CreateSubKey(FirefoxKey)) k.SetValue(null, firefoxPath);
    }

    public static void Unregister(RegistryKey hkcu, string manifestDir)
    {
        foreach (var key in ChromiumKeys) hkcu.DeleteSubKeyTree(key, throwOnMissingSubKey: false);
        var manifestPath = Path.Combine(manifestDir, HostName + ".json");
        if (File.Exists(manifestPath)) File.Delete(manifestPath);
        RemoveFirefox(hkcu, manifestDir);
    }

    /// <summary>Which browsers have Goatload's native host registered for this user.</summary>
    public static IReadOnlyList<(string Browser, bool Registered)> Status(RegistryKey hkcu)
    {
        bool Has(string key) { using var k = hkcu.OpenSubKey(key); return k?.GetValue(null) is string path && File.Exists(path); }
        return [("Edge", Has(ChromiumKeys[0])), ("Chrome", Has(ChromiumKeys[1])), ("Firefox", Has(FirefoxKey))];
    }

    private static void RemoveFirefox(RegistryKey hkcu, string manifestDir)
    {
        hkcu.DeleteSubKeyTree(FirefoxKey, throwOnMissingSubKey: false);
        var path = Path.Combine(manifestDir, FirefoxManifestName);
        if (File.Exists(path)) File.Delete(path);
    }

    private static void WriteManifest(string path, string exePath, string allowedField, IEnumerable<string> allowed)
    {
        var manifest = new Dictionary<string, object>
        {
            ["name"] = HostName,
            ["description"] = "Goatload",
            ["path"] = exePath,
            ["type"] = "stdio",
            [allowedField] = allowed.ToArray(),
        };
        File.WriteAllText(path, JsonSerializer.Serialize(manifest, new JsonSerializerOptions { WriteIndented = true }));
    }
}
