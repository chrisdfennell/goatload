using System.Net.Http;
using Goatload.Core;
using Goatload.Core.Commands;
using Goatload.Core.Downloads;
using Goatload.Core.Private;
using Goatload.Core.Setup;
using Goatload.Core.Store;
using Goatload.Core.Video;
using Microsoft.Win32;

namespace Goatload.App;

/// <summary>The running app as the commands see it.</summary>
public sealed class AppCommandHost(App app) : ICommandHost
{
    public DownloadManager Manager => app.Manager;
    public VideoJobRunner Video => app.VideoRunner;
    public Settings Settings => app.Settings;
    public void SaveSettings(Settings s) => app.SaveSettings(s);
    public Task ApplyEngineSettingsAsync(Settings s) => app.ApplyEngineSettingsAsync(s);
    public Task RestartEngineAsync() => app.RestartEngineAsync();
    public HttpClient Http { get; } = new();
    public PrivateConfig? PrivateConfig => app.PrivateConfig;
    public void SavePrivateConfig(PrivateConfig c) => app.SavePrivateConfig(c);
    public Task ResetPrivatePinAsync(string newPin) => app.ResetPrivatePinAsync(newPin);
    public IReadOnlyList<string> EngineOutput => app.Aria2Output;
    public RegistryKey UserRegistry => Registry.CurrentUser;
    public string ExePath => Environment.ProcessPath!;
    public string DataDir => AppPaths.Data;
    public string IdsJsonPath => Path.Combine(AppContext.BaseDirectory, "ids.json");
    public void AssociationsChanged() => Program.AssociationsChanged();
    public void ShowMain() => app.ShowMain();
    // Queued, so the reply goes out before the pipe closes.
    public void Quit() => app.Dispatcher.BeginInvoke(app.Quit);
    public void Open(string path) => ShellOpen.Open(path);
    public void OpenFolder(DownloadRecord r) => MainWindow.OpenFolder(r);
}
