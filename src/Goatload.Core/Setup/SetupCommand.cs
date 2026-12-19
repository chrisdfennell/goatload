using System.Text.Json;
using Microsoft.Win32;

namespace Goatload.Core.Setup;

/// <summary>What the installer runs: <c>--setup [--autostart] [--handlers]</c> and <c>--uninstall-cleanup</c>.</summary>
public static class SetupCommand
{
    // ids.json key -> where that browser looks for "external extensions" and its store's update URL. Chromium reads
    // these from HKCU as well as HKLM; it accepts only a store update_url there, never a local file.
    private static readonly (string IdKey, string Registry, string UpdateUrl)[] StoreExtensions =
    [
        ("edgeStore", @"Software\Microsoft\Edge\Extensions\", "https://edge.microsoft.com/extensionwebstorebase/v1/crx"),
        ("chromeStore", @"Software\Google\Chrome\Extensions\", "https://clients2.google.com/service/update2/crx"),
    ];

    /// <summary>Registers the native host for every ID in ids.json and offers each store extension whose ID is set.
    /// Autostart and handlers only when asked; an unasked autostart leaves the user's setting alone.</summary>
    public static void Install(RegistryKey hkcu, string exePath, string dataDir, string idsJsonPath, bool autostart, bool handlers)
    {
        var ids = ReadIds(idsJsonPath);
        NativeHostRegistration.Register(hkcu, exePath, Path.Combine(dataDir, "native-host"), ids.Values);
        foreach (var (idKey, registry, updateUrl) in StoreExtensions)
        {
            if (!ids.TryGetValue(idKey, out var id) || !NativeHostRegistration.IsChromiumId(id)) continue;
            using var k = hkcu.CreateSubKey(registry + id);
            k.SetValue("update_url", updateUrl);
        }
        if (handlers) Handlers.Register(hkcu, exePath);
        if (autostart) Autostart.Set(hkcu, true, exePath);
    }

    /// <summary>Removes the registry entries and the native-host manifest files. Never touches the rest of the data folder.
    /// The store extension entries are found through ids.json; without it they stay.</summary>
    public static void Uninstall(RegistryKey hkcu, string dataDir, string idsJsonPath)
    {
        NativeHostRegistration.Unregister(hkcu, Path.Combine(dataDir, "native-host"));
        Handlers.Unregister(hkcu);
        Autostart.Set(hkcu, false, "");
        if (!File.Exists(idsJsonPath)) return;
        var ids = ReadIds(idsJsonPath);
        foreach (var (idKey, registry, _) in StoreExtensions)
            if (ids.TryGetValue(idKey, out var id) && NativeHostRegistration.IsChromiumId(id)) hkcu.DeleteSubKeyTree(registry + id, throwOnMissingSubKey: false);
    }

    /// <summary>The non-empty string values of ids.json, by key.</summary>
    private static Dictionary<string, string> ReadIds(string idsJsonPath)
    {
        using var doc = JsonDocument.Parse(File.ReadAllText(idsJsonPath));
        return doc.RootElement.EnumerateObject()
            .Where(p => p.Value.ValueKind == JsonValueKind.String && !string.IsNullOrEmpty(p.Value.GetString()))
            .ToDictionary(p => p.Name, p => p.Value.GetString()!);
    }
}
