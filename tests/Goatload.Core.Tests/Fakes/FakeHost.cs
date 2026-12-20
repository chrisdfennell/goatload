using Goatload.Core.Commands;
using Goatload.Core.Downloads;
using Goatload.Core.Private;
using Goatload.Core.Store;
using Goatload.Core.Video;
using Microsoft.Win32;

namespace Goatload.Core.Tests.Fakes;

/// <summary>An app for the command runner: a real manager on a fake aria2, a scratch registry key and a temp folder.</summary>
public sealed class FakeHost : ICommandHost, IDisposable
{
    private readonly string _regPath = @"Software\Goatload.Tests-" + Guid.NewGuid().ToString("N");
    public string Root { get; } = Directory.CreateTempSubdirectory("goatload-cmd-").FullName;
    public FakeAria2 Aria { get; } = new();
    public DownloadStore Store { get; }
    public DownloadManager Manager { get; }
    public VideoJobRunner Video { get; }
    public Settings Settings { get; private set; }
    public PrivateConfig? PrivateConfig { get; private set; }
    public List<Settings> EngineApplied { get; } = [];
    public int EngineRestarts { get; private set; }
    public List<string> Calls { get; } = [];
    public RegistryKey UserRegistry { get; }
    public FakeWeb Web { get; } = new();
    public HttpClient Http { get; }

    public FakeHost()
    {
        Settings = new Settings { DownloadRoot = Path.Combine(Root, "dl") };
        Store = new DownloadStore(Path.Combine(Root, "g.db"));
        Video = new VideoJobRunner(Path.Combine(Root, "no-yt-dlp.exe"), null, Path.Combine(Root, "tmp"));
        Manager = new DownloadManager(Store, Aria, () => Settings, TimeProvider.System, torrentsDir: Path.Combine(Root, "torrents"));
        UserRegistry = Registry.CurrentUser.CreateSubKey(_regPath);
        Http = new HttpClient(Web);
    }

    public string PrivateFolder => Path.Combine(Root, "vault");

    public void SetUpPrivate(string pin, params string[] sites) =>
        SavePrivateConfig(new PrivateConfig(PinHash.Create(pin), PrivateFolder, [.. sites]));

    public void SaveSettings(Settings s) => Settings = s;
    public Task ApplyEngineSettingsAsync(Settings s) { EngineApplied.Add(s); return Task.CompletedTask; }
    public Task RestartEngineAsync() { EngineRestarts++; return Task.CompletedTask; }
    public void SavePrivateConfig(PrivateConfig c) { Directory.CreateDirectory(c.Folder); PrivateConfig = c; }
    public Task ResetPrivatePinAsync(string newPin) { PrivateConfig = PrivateConfig! with { Pin = PinHash.Create(newPin) }; return Task.CompletedTask; }
    public IReadOnlyList<string> EngineOutput => [];
    public string ExePath => Path.Combine(Root, "Goatload.exe");
    public string DataDir => Root;
    public string IdsJsonPath => Path.Combine(Root, "ids.json");
    public void AssociationsChanged() => Calls.Add("associations");
    public void ShowMain() => Calls.Add("show");
    public void Quit() => Calls.Add("quit");
    public void Open(string path) => Calls.Add("open " + path);
    public void OpenFolder(DownloadRecord r) => Calls.Add("folder " + r.Dir);

    public void Dispose()
    {
        UserRegistry.Dispose();
        Registry.CurrentUser.DeleteSubKeyTree(_regPath, throwOnMissingSubKey: false);
        Store.Dispose();
        try { Directory.Delete(Root, true); } catch { }
    }
}
