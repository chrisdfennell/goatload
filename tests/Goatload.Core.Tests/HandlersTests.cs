using Goatload.Core.Setup;
using Microsoft.Win32;

namespace Goatload.Core.Tests;

public sealed class HandlersTests : IDisposable
{
    private const string Exe = @"C:\Apps\Goatload\Goatload.exe";
    private readonly string _path = @"Software\Goatload.Tests-" + Guid.NewGuid().ToString("N");
    private readonly RegistryKey _root;

    public HandlersTests() => _root = Registry.CurrentUser.CreateSubKey(_path);

    public void Dispose()
    {
        _root.Dispose();
        Registry.CurrentUser.DeleteSubKeyTree(_path, throwOnMissingSubKey: false);
    }

    private string? Get(string key, string? name = null)
    {
        using var k = _root.OpenSubKey(key);
        return k?.GetValue(name) as string;
    }

    [Fact]
    public void Register_WritesProgIdsAndCapabilities()
    {
        Handlers.Register(_root, Exe);
        var cmd = $"\"{Exe}\" \"%1\"";
        Assert.Equal("Torrent file", Get(@"Software\Classes\Goatload.Torrent"));
        Assert.Equal($"\"{Exe}\",0", Get(@"Software\Classes\Goatload.Torrent\DefaultIcon"));
        Assert.Equal(cmd, Get(@"Software\Classes\Goatload.Torrent\shell\open\command"));
        Assert.Equal("", Get(@"Software\Classes\Goatload.Magnet", "URL Protocol"));
        Assert.Equal(cmd, Get(@"Software\Classes\Goatload.Magnet\shell\open\command"));
        Assert.Equal("Goatload.Torrent", Get(@"Software\Classes\.torrent"));
        Assert.Equal("", Get(@"Software\Classes\.torrent\OpenWithProgids", "Goatload.Torrent"));
        Assert.Equal("URL:Magnet link", Get(@"Software\Classes\magnet"));
        Assert.Equal("", Get(@"Software\Classes\magnet", "URL Protocol"));
        Assert.Equal(cmd, Get(@"Software\Classes\magnet\shell\open\command"));
        Assert.Equal("Goatload", Get(@"Software\Goatload\Capabilities", "ApplicationName"));
        Assert.Equal("Goatload.Torrent", Get(@"Software\Goatload\Capabilities\FileAssociations", ".torrent"));
        Assert.Equal("Goatload.Magnet", Get(@"Software\Goatload\Capabilities\URLAssociations", "magnet"));
        Assert.Equal(@"Software\Goatload\Capabilities", Get(@"Software\RegisteredApplications", "Goatload"));
        Assert.Equal(HandlerState.Ours, Handlers.State(_root, Exe));
    }

    [Fact]
    public void Unregister_RemovesOnlyOurKeys()
    {
        using (var z = _root.CreateSubKey(@"Software\Classes\.zip")) z.SetValue("", "zipfile");
        using (var r = _root.CreateSubKey(@"Software\RegisteredApplications")) r.SetValue("Other", "x");
        Handlers.Register(_root, Exe);
        Handlers.Unregister(_root);
        Assert.Equal("zipfile", Get(@"Software\Classes\.zip"));
        Assert.Equal("x", Get(@"Software\RegisteredApplications", "Other"));
        Assert.Null(Get(@"Software\Classes\Goatload.Torrent"));
        Assert.Null(Get(@"Software\Classes\Goatload.Magnet"));
        Assert.Null(Get(@"Software\Classes\magnet"));
        Assert.Null(Get(@"Software\Goatload\Capabilities", "ApplicationName"));
        Assert.Null(Get(@"Software\RegisteredApplications", "Goatload"));
        Assert.Equal(HandlerState.NotRegistered, Handlers.State(_root, Exe));
        Handlers.Unregister(_root); // twice: no throw
    }

    [Fact]
    public void Unregister_LeavesAnotherAppsTorrentAssociation()
    {
        using (var t = _root.CreateSubKey(@"Software\Classes\.torrent")) t.SetValue("", "Other.Torrent");
        Handlers.Unregister(_root);
        Assert.Equal("Other.Torrent", Get(@"Software\Classes\.torrent"));
    }

    [Fact]
    public void Unregister_WithUnrelatedSubkeyInTorrentKey_DoesNotThrowAndFinishesCleanup()
    {
        Handlers.Register(_root, Exe);
        using (var n = _root.CreateSubKey(@"Software\Classes\.torrent\ShellNew")) n.SetValue("NullFile", "");
        Handlers.Unregister(_root);
        Assert.NotNull(_root.OpenSubKey(@"Software\Classes\.torrent\ShellNew"));
        Assert.Null(Get(@"Software\Classes\.torrent"));
        Assert.Null(Get(@"Software\Classes\magnet"));
        Assert.Null(Get(@"Software\RegisteredApplications", "Goatload"));
    }

    [Fact]
    public void Unregister_AfterRegister_RemovesTorrentKey()
    {
        Handlers.Register(_root, Exe);
        Handlers.Unregister(_root);
        Assert.Null(_root.OpenSubKey(@"Software\Classes\.torrent"));
    }

    [Fact]
    public void State_TakenByOther_WhenUserChoiceElsewhere()
    {
        Handlers.Register(_root, Exe);
        using (var k = _root.CreateSubKey(@"Software\Microsoft\Windows\CurrentVersion\Explorer\FileExts\.torrent\UserChoice")) k.SetValue("ProgId", "Other.Torrent");
        Assert.Equal(HandlerState.TakenByOther, Handlers.State(_root, Exe));
    }

    [Fact]
    public void State_Ours_WhenUserChoiceIsOurs()
    {
        Handlers.Register(_root, Exe);
        using (var k = _root.CreateSubKey(@"Software\Microsoft\Windows\Shell\Associations\UrlAssociations\magnet\UserChoice")) k.SetValue("ProgId", "Goatload.Magnet");
        Assert.Equal(HandlerState.Ours, Handlers.State(_root, Exe));
    }
}
