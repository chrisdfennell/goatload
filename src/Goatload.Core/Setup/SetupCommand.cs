using System.Text.Json;
using Microsoft.Win32;

namespace Goatload.Core.Setup;

/// <summary>What the installer runs: <c>--setup [--autostart] [--handlers]</c> and <c>--uninstall-cleanup</c>.</summary>
public static class SetupCommand
{
    /// <summary>Registers the native host for every ID in ids.json. Autostart and handlers only when asked; an unasked autostart leaves the user's setting alone.</summary>
    public static void Install(RegistryKey hkcu, string exePath, string dataDir, string idsJsonPath, bool autostart, bool handlers)
    {
        using var doc = JsonDocument.Parse(File.ReadAllText(idsJsonPath));
        var ids = doc.RootElement.EnumerateObject()
            .Select(p => p.Value.ValueKind == JsonValueKind.String ? p.Value.GetString() : null)
            .Where(s => !string.IsNullOrEmpty(s)).Select(s => s!).ToList();
        NativeHostRegistration.Register(hkcu, exePath, Path.Combine(dataDir, "native-host"), ids);
        if (handlers) Handlers.Register(hkcu, exePath);
        if (autostart) Autostart.Set(hkcu, true, exePath);
    }

    /// <summary>Removes the registry entries and the native-host manifest file. Never touches the rest of the data folder.</summary>
    public static void Uninstall(RegistryKey hkcu, string dataDir)
    {
        NativeHostRegistration.Unregister(hkcu, Path.Combine(dataDir, "native-host"));
        Handlers.Unregister(hkcu);
        Autostart.Set(hkcu, false, "");
    }
}
