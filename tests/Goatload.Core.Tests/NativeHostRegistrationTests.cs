using System.Text.Json;
using Goatload.Core.Setup;
using Microsoft.Win32;

namespace Goatload.Core.Tests;

public sealed class NativeHostRegistrationTests : IDisposable
{
    private const string IdA = "ffghlcncmnfmonecoogkmehoinckmofk";
    private const string IdB = "abcdefghijklmnopabcdefghijklmnop";
    private const string EdgeKey = @"Software\Microsoft\Edge\NativeMessagingHosts\com.goatload.host";
    private const string ChromeKey = @"Software\Google\Chrome\NativeMessagingHosts\com.goatload.host";

    private readonly string _path = @"Software\Goatload.Tests\" + Guid.NewGuid().ToString("N");
    private readonly RegistryKey _root;
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "goatload-nh-" + Guid.NewGuid().ToString("N"));
    private string ManifestPath => Path.Combine(_dir, "com.goatload.host.json");

    public NativeHostRegistrationTests() => _root = Registry.CurrentUser.CreateSubKey(_path);

    public void Dispose()
    {
        _root.Dispose();
        Registry.CurrentUser.DeleteSubKeyTree(_path, throwOnMissingSubKey: false);
        using (var parent = Registry.CurrentUser.OpenSubKey(@"Software\Goatload.Tests"))
            if (parent is { SubKeyCount: 0, ValueCount: 0 }) Registry.CurrentUser.DeleteSubKey(@"Software\Goatload.Tests", false);
        try { Directory.Delete(_dir, true); } catch { }
    }

    private string? Default(string key)
    {
        using var k = _root.OpenSubKey(key);
        return k?.GetValue(null) as string;
    }

    [Fact]
    public void Register_WritesManifestWithOrigins()
    {
        NativeHostRegistration.Register(_root, @"C:\Apps\Goatload\Goatload.exe", _dir, [IdA, IdB]);
        using var doc = JsonDocument.Parse(File.ReadAllText(ManifestPath));
        var m = doc.RootElement;
        Assert.Equal("com.goatload.host", m.GetProperty("name").GetString());
        Assert.Equal("Goatload", m.GetProperty("description").GetString());
        Assert.Equal(@"C:\Apps\Goatload\Goatload.exe", m.GetProperty("path").GetString());
        Assert.Equal("stdio", m.GetProperty("type").GetString());
        Assert.Equal([$"chrome-extension://{IdA}/", $"chrome-extension://{IdB}/"],
            m.GetProperty("allowed_origins").EnumerateArray().Select(e => e.GetString()));
    }

    [Fact]
    public void Register_WritesEdgeAndChromeKeys()
    {
        NativeHostRegistration.Register(_root, @"C:\x\Goatload.exe", _dir, [IdA]);
        Assert.Equal(ManifestPath, Default(EdgeKey));
        Assert.Equal(ManifestPath, Default(ChromeKey));
    }

    [Fact]
    public void Register_RejectsBadIds()
    {
        Assert.Throws<ArgumentException>(() => NativeHostRegistration.Register(_root, @"C:\x\Goatload.exe", _dir, ["not-an-id"]));
        Assert.Throws<ArgumentException>(() => NativeHostRegistration.Register(_root, @"C:\x\Goatload.exe", _dir, []));
        Assert.Null(Default(EdgeKey));
    }

    [Fact]
    public void Unregister_RemovesKeysAndFile()
    {
        NativeHostRegistration.Register(_root, @"C:\x\Goatload.exe", _dir, [IdA]);
        NativeHostRegistration.Unregister(_root, _dir);
        Assert.Null(Default(EdgeKey));
        Assert.Null(Default(ChromeKey));
        Assert.False(File.Exists(ManifestPath));
        NativeHostRegistration.Unregister(_root, _dir); // twice: no throw
    }
}
