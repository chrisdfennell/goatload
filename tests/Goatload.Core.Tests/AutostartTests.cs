using Goatload.Core.Setup;
using Microsoft.Win32;

namespace Goatload.Core.Tests;

public sealed class AutostartTests : IDisposable
{
    private readonly string _path = @"Software\Goatload.Tests\" + Guid.NewGuid().ToString("N");
    private readonly RegistryKey _root;

    public AutostartTests() => _root = Registry.CurrentUser.CreateSubKey(_path);

    public void Dispose()
    {
        _root.Dispose();
        Registry.CurrentUser.DeleteSubKeyTree(_path, throwOnMissingSubKey: false);
        using var parent = Registry.CurrentUser.OpenSubKey(@"Software\Goatload.Tests", writable: true);
        if (parent is { SubKeyCount: 0, ValueCount: 0 }) Registry.CurrentUser.DeleteSubKey(@"Software\Goatload.Tests", false);
    }

    private object? RunValue()
    {
        using var run = _root.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Run");
        return run?.GetValue("Goatload");
    }

    [Fact]
    public void Set_On_WritesQuotedExeWithTray()
    {
        Autostart.Set(_root, true, @"C:\Apps\Goat load\Goatload.exe");
        Assert.Equal("\"C:\\Apps\\Goat load\\Goatload.exe\" --tray", RunValue());
    }

    [Fact]
    public void Set_Off_RemovesValue()
    {
        Autostart.Set(_root, true, @"C:\x\Goatload.exe");
        Autostart.Set(_root, false, @"C:\x\Goatload.exe");
        Assert.Null(RunValue());
        Autostart.Set(_root, false, @"C:\x\Goatload.exe"); // already off: no throw
    }

    [Fact]
    public void IsOn_ReflectsValue()
    {
        Assert.False(Autostart.IsOn(_root));
        Autostart.Set(_root, true, @"C:\x\Goatload.exe");
        Assert.True(Autostart.IsOn(_root));
    }
}
