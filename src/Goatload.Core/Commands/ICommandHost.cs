using Goatload.Core.Downloads;
using Goatload.Core.Private;
using Goatload.Core.Store;
using Goatload.Core.Video;
using Microsoft.Win32;

namespace Goatload.Core.Commands;

/// <summary>What the commands need from the running app. The WPF app implements it; tests use a fake.</summary>
public interface ICommandHost
{
    DownloadManager Manager { get; }
    VideoJobRunner Video { get; }
    Settings Settings { get; }
    void SaveSettings(Settings s);
    /// <summary>Speed limit and connections, into the running engine.</summary>
    Task ApplyEngineSettingsAsync(Settings s);
    /// <summary>A new BitTorrent port only takes in a new engine.</summary>
    Task RestartEngineAsync();
    /// <summary>For reading pages (grab).</summary>
    HttpClient Http { get; }
    PrivateConfig? PrivateConfig { get; }
    void SavePrivateConfig(PrivateConfig c);
    Task ResetPrivatePinAsync(string newPin);
    IReadOnlyList<string> EngineOutput { get; }
    /// <summary>HKCU (tests: a scratch key under it).</summary>
    RegistryKey UserRegistry { get; }
    string ExePath { get; }
    string DataDir { get; }
    string IdsJsonPath { get; }
    void AssociationsChanged();
    void ShowMain();
    /// <summary>Quits after the reply has gone out.</summary>
    void Quit();
    void Open(string path);
    void OpenFolder(DownloadRecord r);
}
