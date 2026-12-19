using Microsoft.Win32;

namespace Goatload.Core.Setup;

/// <summary>Start with Windows: the per-user Run key, starting hidden in the tray.</summary>
public static class Autostart
{
    private const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
    private const string Name = "Goatload";

    public static void Set(RegistryKey hkcu, bool on, string exePath)
    {
        using var run = hkcu.CreateSubKey(RunKey);
        if (on) run.SetValue(Name, $"\"{exePath}\" --tray");
        else run.DeleteValue(Name, throwOnMissingValue: false);
    }

    public static bool IsOn(RegistryKey hkcu)
    {
        using var run = hkcu.OpenSubKey(RunKey);
        return run?.GetValue(Name) is string;
    }
}
