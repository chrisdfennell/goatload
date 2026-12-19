using System.Text.Json;
using Goatload.Core.Setup;
using Microsoft.Win32;

namespace Goatload.Core.Tests;

public sealed class SetupCommandTests : IDisposable
{
    private const string IdA = "ffghlcncmnfmonecoogkmehoinckmofk";
    private const string IdB = "abcdefghijklmnopabcdefghijklmnop";
    private const string Exe = @"C:\Apps\Goatload\Goatload.exe";

    private readonly string _path = @"Software\Goatload.Tests-" + Guid.NewGuid().ToString("N");
    private readonly RegistryKey _root;
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "goatload-setup-" + Guid.NewGuid().ToString("N"));
    private string ManifestPath => Path.Combine(_dir, "native-host", "com.goatload.host.json");

    public SetupCommandTests()
    {
        _root = Registry.CurrentUser.CreateSubKey(_path);
        Directory.CreateDirectory(_dir);
    }

    public void Dispose()
    {
        _root.Dispose();
        Registry.CurrentUser.DeleteSubKeyTree(_path, throwOnMissingSubKey: false);
        try { Directory.Delete(_dir, true); } catch { }
    }

    private string Ids(string json)
    {
        var p = Path.Combine(_dir, "ids.json");
        File.WriteAllText(p, json);
        return p;
    }

    private string[] Origins()
    {
        using var doc = JsonDocument.Parse(File.ReadAllText(ManifestPath));
        return doc.RootElement.GetProperty("allowed_origins").EnumerateArray().Select(e => e.GetString()!).ToArray();
    }

    private object? RunValue()
    {
        using var run = _root.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Run");
        return run?.GetValue("Goatload");
    }

    private bool Has(string sub) { using var k = _root.OpenSubKey(sub); return k != null; }

    [Fact]
    public void Install_RegistersBothIdsWhenStoreIdSet()
    {
        SetupCommand.Install(_root, Exe, _dir, Ids($$"""{ "unpacked": "{{IdA}}", "edgeStore": "{{IdB}}" }"""), false, false);
        Assert.Equal([$"chrome-extension://{IdA}/", $"chrome-extension://{IdB}/"], Origins());
    }

    [Fact]
    public void Install_SkipsNullStoreId()
    {
        SetupCommand.Install(_root, Exe, _dir, Ids($$"""{ "unpacked": "{{IdA}}", "edgeStore": null }"""), false, false);
        Assert.Equal([$"chrome-extension://{IdA}/"], Origins());
    }

    [Fact]
    public void Install_Handlers_OnlyWhenAsked()
    {
        var ids = Ids($$"""{ "unpacked": "{{IdA}}", "edgeStore": null }""");
        SetupCommand.Install(_root, Exe, _dir, ids, false, false);
        Assert.False(Has(@"Software\Classes\magnet"));
        SetupCommand.Install(_root, Exe, _dir, ids, false, true);
        Assert.True(Has(@"Software\Classes\magnet"));
    }

    [Fact]
    public void Install_Autostart_OnlyWhenAsked()
    {
        var ids = Ids($$"""{ "unpacked": "{{IdA}}", "edgeStore": null }""");
        SetupCommand.Install(_root, Exe, _dir, ids, false, false);
        Assert.Null(RunValue());
        SetupCommand.Install(_root, Exe, _dir, ids, true, false);
        Assert.NotNull(RunValue());
        SetupCommand.Install(_root, Exe, _dir, ids, false, false); // not asked: leaves the user's setting alone
        Assert.NotNull(RunValue());
    }

    [Fact]
    public void Uninstall_RemovesEverythingInstallWrote()
    {
        SetupCommand.Install(_root, Exe, _dir, Ids($$"""{ "unpacked": "{{IdA}}", "edgeStore": null }"""), true, true);
        SetupCommand.Uninstall(_root, _dir);
        Assert.Null(RunValue());
        Assert.False(File.Exists(ManifestPath));
        Assert.False(Has(@"Software\Classes\magnet"));
        Assert.False(Has(@"Software\Microsoft\Edge\NativeMessagingHosts\com.goatload.host"));
        Assert.False(Has(@"Software\Google\Chrome\NativeMessagingHosts\com.goatload.host"));
        Assert.False(Has(@"Software\Classes\Goatload.Torrent"));
        using var classes = _root.OpenSubKey(@"Software\Classes");
        Assert.DoesNotContain(classes?.GetSubKeyNames() ?? [], n => n.StartsWith("Goatload", StringComparison.OrdinalIgnoreCase));
    }
}
