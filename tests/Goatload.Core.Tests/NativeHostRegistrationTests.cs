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
    private const string FirefoxKey = @"Software\Mozilla\NativeMessagingHosts\com.goatload.host";
    private const string Gecko = "goatload@goatload.app";

    private readonly string _path = @"Software\Goatload.Tests-" + Guid.NewGuid().ToString("N");
    private readonly RegistryKey _root;
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "goatload-nh-" + Guid.NewGuid().ToString("N"));
    private string ManifestPath => Path.Combine(_dir, "com.goatload.host.json");
    private string FirefoxManifestPath => Path.Combine(_dir, "com.goatload.host.firefox.json");

    public NativeHostRegistrationTests() => _root = Registry.CurrentUser.CreateSubKey(_path);

    public void Dispose()
    {
        _root.Dispose();
        Registry.CurrentUser.DeleteSubKeyTree(_path, throwOnMissingSubKey: false);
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

    [Fact]
    public void Register_GeckoId_WritesSeparateFirefoxManifestAndKey()
    {
        NativeHostRegistration.Register(_root, @"C:\Apps\Goatload\Goatload.exe", _dir, [IdA, Gecko]);
        using var doc = JsonDocument.Parse(File.ReadAllText(FirefoxManifestPath));
        var m = doc.RootElement;
        Assert.Equal("com.goatload.host", m.GetProperty("name").GetString());
        Assert.Equal(@"C:\Apps\Goatload\Goatload.exe", m.GetProperty("path").GetString());
        Assert.Equal("stdio", m.GetProperty("type").GetString());
        Assert.Equal([Gecko], m.GetProperty("allowed_extensions").EnumerateArray().Select(e => e.GetString()));
        Assert.False(m.TryGetProperty("allowed_origins", out _));
        Assert.Equal(FirefoxManifestPath, Default(FirefoxKey));

        // The Chromium manifest names only the Chromium IDs.
        using var chromium = JsonDocument.Parse(File.ReadAllText(ManifestPath));
        Assert.Equal([$"chrome-extension://{IdA}/"],
            chromium.RootElement.GetProperty("allowed_origins").EnumerateArray().Select(e => e.GetString()));
    }

    [Fact]
    public void Register_NoGeckoId_NoFirefoxEntry()
    {
        NativeHostRegistration.Register(_root, @"C:\x\Goatload.exe", _dir, [IdA]);
        Assert.Null(Default(FirefoxKey));
        Assert.False(File.Exists(FirefoxManifestPath));
    }

    [Fact]
    public void Register_GeckoId_ReRegisterWithoutIt_RemovesFirefoxEntry()
    {
        NativeHostRegistration.Register(_root, @"C:\x\Goatload.exe", _dir, [IdA, Gecko]);
        NativeHostRegistration.Register(_root, @"C:\x\Goatload.exe", _dir, [IdA]);
        Assert.Null(Default(FirefoxKey));
        Assert.False(File.Exists(FirefoxManifestPath));
    }

    [Fact]
    public void Register_RejectsBadGeckoId()
    {
        Assert.Throws<ArgumentException>(() => NativeHostRegistration.Register(_root, @"C:\x\Goatload.exe", _dir, [IdA, "goatload@"]));
        Assert.Throws<ArgumentException>(() => NativeHostRegistration.Register(_root, @"C:\x\Goatload.exe", _dir, [Gecko])); // a Chromium ID is required
    }

    [Fact]
    public void Unregister_RemovesFirefoxKeyAndFile()
    {
        NativeHostRegistration.Register(_root, @"C:\x\Goatload.exe", _dir, [IdA, Gecko]);
        NativeHostRegistration.Unregister(_root, _dir);
        Assert.Null(Default(FirefoxKey));
        Assert.False(File.Exists(FirefoxManifestPath));
    }

    [Theory]
    [InlineData(true, "chrome-extension://ffghlcncmnfmonecoogkmehoinckmofk/", "--parent-window=0")]
    [InlineData(true, @"C:\Users\x\AppData\Local\Goatload\native-host\com.goatload.host.firefox.json", "goatload@goatload.app")]
    [InlineData(true, "--native-host")]
    [InlineData(false, @"C:\Downloads\some.torrent")]
    [InlineData(false, @"C:\Downloads\com.goatload.host.firefox.json")] // Firefox always passes the add-on ID too
    [InlineData(false)]
    public void IsBrowserLaunch_ChromiumFirefoxAndFlag(bool expected, params string[] args)
        => Assert.Equal(expected, NativeHostRegistration.IsBrowserLaunch(args));
}
