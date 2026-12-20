using System.Windows;
using System.Windows.Input;
using System.Windows.Shell;
using System.Windows.Threading;
using Goatload.Core;
using Goatload.Core.Aria2;
using Goatload.Core.Commands;
using Goatload.Core.Downloads;
using Goatload.Core.Ipc;
using Goatload.Core.Private;
using Goatload.Core.Store;
using Goatload.Core.Ui;
using Goatload.Core.Video;

namespace Goatload.App;

public partial class App : Application
{
    private readonly string[] _args;
    private readonly SettingsStore _settingsStore = new(AppPaths.Data);
    private FinishedToasts? _toasts;
    private readonly Dictionary<long, TorrentPickerWindow> _pickers = [];
    /// <summary>Private catch boxes and pickers hidden by the lock; shown again on unlock, never closed (that would drop the download).</summary>
    private readonly List<Window> _hiddenPrivate = [];
    private Aria2Process? _aria;
    private string? _aria2c;
    private DownloadStore? _store;
    private PipeServer? _pipe;
    private DispatcherTimer? _timer;
    private DispatcherTimer? _updateTimer;
    private DispatcherTimer? _lockTimer;
    private MainWindow? _main;
    private bool _polling;
    private bool _quitting;
    private bool _folderDialogOpen;

    public App(string[] args)
    {
        _args = args;
        PrivateLock = new PrivateLock(() => PrivateConfig?.Pin, TimeProvider.System);
        PrivateLock.Locked += HidePrivateWindows;
    }

    private void HidePrivateWindows()
    {
        foreach (Window w in Windows)
        {
            if (!w.IsVisible || w is not (CatchWindow { ShowsPrivate: true } or TorrentPickerWindow { ShowsPrivate: true } or GrabWindow { ShowsPrivate: true })) continue;
            w.Hide();
            _hiddenPrivate.Add(w);
            w.Closed += (_, _) => _hiddenPrivate.Remove(w);
        }
    }

    /// <summary>After an unlock: the private catch boxes and pickers the lock hid come back.</summary>
    public void ShowHiddenPrivateWindows()
    {
        foreach (var w in _hiddenPrivate.ToList())
        {
            // A PIN reset forgot its row: the picker must not come back (Close only runs Closed, no manager call).
            var gone = w is TorrentPickerWindow && _pickers.FirstOrDefault(p => p.Value == w) is { Value: not null } e
                && Manager.Current.All(s => s.Record.Id != e.Key);
            if (gone) w.Close(); else w.Show();
        }
        _hiddenPrivate.Clear();
    }

    public static new App Current => (App)Application.Current;
    public Settings Settings { get; private set; } = new();
    public DownloadManager Manager { get; private set; } = null!;
    public VideoJobRunner VideoRunner { get; private set; } = null!;
    public Tray Tray { get; private set; } = null!;
    /// <summary>The command line's and MCP's commands, served on the pipe.</summary>
    public CommandRunner Commands { get; private set; } = null!;
    public IReadOnlyList<string> Aria2Output => _aria?.RecentOutput ?? [];
    public bool Quitting => _quitting;

    /// <summary>The boxes' note when the private folder isn't there (its drive is gone); no path on purpose.</summary>
    public const string PrivateFolderUnreachable = "The private folder can't be reached right now. The download will wait, paused, until its drive is back.";
    /// <summary>A private download's folder may never be a public one (Downloads, the download root, or inside them).</summary>
    public const string PrivateFolderPublic = "Private downloads go outside Downloads, Goatload's download folder and every category folder.";
    public PrivateVault Vault { get; } = new(AppPaths.Data);
    /// <summary>Null until private mode is set up (or when the vault can't be read).</summary>
    public PrivateConfig? PrivateConfig { get; private set; }
    /// <summary>The one lock for the private section; windows listen to its Locked event.</summary>
    public PrivateLock PrivateLock { get; }

    protected override async void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        // A click handler that throws must not take Goatload down: aria2 stops with the process, and every download with it.
        DispatcherUnhandledException += (_, ev) =>
        {
            ev.Handled = true;
            // While closing, a stuck invisible process would hold the instance mutex: end it whatever went wrong.
            if (_quitting) Shutdown();
            else GoatDialog.Problem(null, "Something went wrong", "Goatload kept running. This is what went wrong:", ev.Exception.Message);
        };
        try
        {
            Settings = _settingsStore.Load();
            ApplyTheme(Settings.Theme);
            try { PrivateConfig = Vault.Load(); }
            catch (Exception) { PrivateConfig = null; } // unreadable vault (other user, corrupt): treat as not set up

            _aria2c = ToolPaths.Find("aria2c.exe");
            if (_aria2c == null)
            {
                GoatDialog.Problem(null, "The download engine is missing",
                    "Goatload needs aria2c.exe in its tools\\aria2 folder. Reinstall Goatload, or run scripts\\get-tools.ps1 in the source folder.");
                Shutdown(1);
                return;
            }
            _aria = await StartAria2Async();
            _store = new DownloadStore(Path.Combine(AppPaths.Data, "goatload.db"));
            Manager = new DownloadManager(_store, _aria.Client, () => Settings, TimeProvider.System, VideoRunner = NewVideoRunner());
            Manager.Changed += list => Dispatcher.InvokeAsync(() => OnChanged(list));
            Manager.FilesNeeded += (id, files) => Dispatcher.InvokeAsync(() => ShowPicker(id, files));
            Manager.PrivateFolderMissing += () => Dispatcher.InvokeAsync(ShowPrivateFolderMissing);
            _toasts = new FinishedToasts(_store.ListAll());

            Tray = new Tray(this);
            Commands = new CommandRunner(new AppCommandHost(this), TimeProvider.System);
            _pipe = new PipeServer(PipeNames.ForCurrentUser(), new MessageRouter(this).HandleAsync);
            _pipe.Start();

            await Manager.RestoreAsync();
            _timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(1000) };
            _timer.Tick += async (_, _) => await PollAsync();
            _timer.Start();

            // yt-dlp breaks when sites change: keep the bundled copy fresh, a minute after start and then every 6 h.
            _updateTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(60) };
            _updateTimer.Tick += async (_, _) =>
            {
                _updateTimer.Interval = TimeSpan.FromHours(6);
                await UpdateYtDlpAsync();
            };
            _updateTimer.Start();

            // Clicks, wheel and keys in a Goatload window keep the private section open; the timer relocks it when idle.
            // Not mouse moves: WPF fakes those after every layout pass, and the list relays out each second.
            InputManager.Current.PreProcessInput += (_, ev) =>
            {
                if (ev.StagingItem.Input is MouseButtonEventArgs or MouseWheelEventArgs or KeyEventArgs && PrivateLock.IsUnlocked) PrivateLock.Touch();
            };
            _lockTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(15) };
            _lockTimer.Tick += (_, _) => _ = PrivateLock.IsUnlocked; // reading it relocks after the idle time
            _lockTimer.Start();

            SetupWindow? setup = null;
            if (!Settings.FirstRunDone)
            {
                if (PrivateConfig == null) (setup = new SetupWindow(this, 1)).Show();
                else SaveSettings(Settings with { FirstRunDone = true }); // never replace an existing PIN unasked
            }

            await RouteArgsAsync(_args);
            setup?.Activate(); // in front of the main window
        }
        catch (Exception ex)
        {
            _quitting = true;
            GoatDialog.Problem(null, "Goatload couldn't start", "Close it and start it again. If it keeps happening, this is what went wrong:", ex.Message);
            try { await ShutdownEnginesAsync(); }
            finally { Shutdown(1); }
        }
    }

    private Task<Aria2Process> StartAria2Async()
    {
        var (port, secret) = Aria2Process.NewEndpoint();
        return Aria2Process.StartAsync(_aria2c!,
            new Aria2Config(port, secret, Environment.ProcessId, Settings.Connections, Settings.MaxConcurrent, Settings.SpeedLimitKBps,
                Settings.BtPort, Path.Combine(AppPaths.Data, "dht.dat")));
    }

    /// <summary>A new BitTorrent port needs a new aria2: the old one stops gracefully and every unfinished job goes to the new one.</summary>
    public async Task RestartEngineAsync()
    {
        // Last upload totals first: a finished torrent has no control file to carry them.
        try { await Manager.PollOnceAsync(); } catch (Exception) { }
        await Manager.RestartEngineAsync(async () =>
        {
            var old = _aria!;
            _aria = null; // a failed start must not leave a disposed process to dispose again at quit
            await old.DisposeAsync();
            _aria = await StartAria2Async();
            return _aria.Client;
        });
    }

    /// <summary>A missing yt-dlp is not a startup error: video jobs fail with "yt-dlp not found", files keep working.</summary>
    private static VideoJobRunner NewVideoRunner()
    {
        var tmp = Path.Combine(AppPaths.Data, "tmp");
        // Cookie files for yt-dlp live here only while it runs; anything left is from a crash.
        try { if (Directory.Exists(tmp)) Directory.Delete(tmp, true); } catch (IOException) { } catch (UnauthorizedAccessException) { }
        Directory.CreateDirectory(tmp);
        var ytDlp = ToolPaths.Find("yt-dlp.exe") ?? Path.Combine(AppContext.BaseDirectory, "tools", "yt-dlp", "yt-dlp.exe");
        var ffmpeg = ToolPaths.Find("ffmpeg.exe");
        return new VideoJobRunner(ytDlp, ffmpeg == null ? null : Path.GetDirectoryName(ffmpeg), tmp);
    }

    private async Task UpdateYtDlpAsync()
    {
        var ytDlp = ToolPaths.Find("yt-dlp.exe");
        if (_quitting || ytDlp == null || !YtDlpUpdate.IsOurs(ytDlp, AppContext.BaseDirectory)
            || !YtDlpUpdate.IsDue(Settings.YtDlpLastUpdate, DateTimeOffset.Now)) return;
        // Never swap the exe under a running job.
        if (Manager.Current.Any(s => s.Record.Kind == DownloadKind.Video && s.Record.Status is DownloadStatus.Downloading or DownloadStatus.Joining)) return;
        if (!await YtDlpUpdate.RunAsync(ytDlp)) return;
        Settings = Settings with { YtDlpLastUpdate = DateTimeOffset.Now };
        _settingsStore.Save(Settings);
    }

    private async Task PollAsync()
    {
        if (_polling || _quitting) return;
        _polling = true;
        try { await Manager.PollOnceAsync(); }
        catch (Exception) { } // aria2 busy or restarting; the next tick tries again
        finally { _polling = false; }
    }

    private void OnChanged(IReadOnlyList<DownloadSnapshot> list)
    {
        long total = 0;
        foreach (var s in list)
        {
            total += s.SpeedBps;
            if (!_toasts!.ShouldNotify(s.Record)) continue;
            var (title, body) = Notices.Finished(s.Record);
            Tray.Notify(title, body);
        }
        Tray.SetSpeed(total);
        // A torrent picked from the command line: its picker has nothing left to do.
        foreach (var (id, picker) in _pickers.ToList())
            if (list.FirstOrDefault(s => s.Record.Id == id) is not { Record.Status: DownloadStatus.PickingFiles }) picker.Close();
        _main?.Model.Update(list, total);
    }

    public async void OnArgs(string[] args) => await RouteArgsAsync(args);

    /// <summary>
    /// A magnet or .torrent goes to the torrent flow; its file picker is the UI, so a .torrent file doesn't open the
    /// main window (a magnet does, to show "Getting info"). Anything else just shows the main window unless --tray.
    /// </summary>
    private async Task RouteArgsAsync(string[] args)
    {
        var (kind, value) = ArgRouter.Classify(args);
        if (kind is not (ArgKind.Magnet or ArgKind.TorrentFile))
        {
            if (kind != ArgKind.Tray) ShowMain();
            return;
        }
        try
        {
            AddTorrentResult result;
            if (kind == ArgKind.Magnet) result = await Manager.AddMagnetAsync(value);
            else
            {
                if (new FileInfo(value).Length > DownloadManager.MaxTorrentBytes) throw new NotATorrentException();
                result = await Manager.AddTorrentFileAsync(await File.ReadAllBytesAsync(value));
            }
            // Its picker is the row's UI, but a private one's shows the name and folder: not while locked.
            if (result.AlreadyThere && result.Record.Status == DownloadStatus.PickingFiles && !(result.Record.IsPrivate && !PrivateLock.IsUnlocked))
                await Manager.ReopenPickerAsync(result.Record.Id);
            else if (result.AlreadyThere)
            {
                ShowMain();
                // Only a row the current view shows: Rows also holds hidden (private) ones.
                var row = _main!.Model.Rows.FirstOrDefault(r => r.Id == result.Record.Id);
                if (row != null && _main.Model.IsVisible(row)) _main.SelectOnly(row);
            }
            else if (kind == ArgKind.Magnet) ShowMain();
        }
        catch (NotATorrentException ex)
        {
            GoatDialog.Problem(null, ex.Message, "Nothing was added.");
        }
        catch (Exception ex)
        {
            // aria2 refusing a magnet or file must never take the app (and its downloads) down.
            GoatDialog.Problem(null, "Goatload couldn't add that", ex.Message);
        }
    }

    public void ShowMain()
    {
        _main ??= new MainWindow(this);
        _main.Show();
        if (_main.WindowState == WindowState.Minimized) _main.WindowState = WindowState.Normal;
        _main.Activate();
        _main.Model.Update(Manager.Current, Manager.TotalSpeedBps);
    }

    public void ShowAddUrl() => new AddUrlWindow(this).Show();

    public void ShowSettings(Window owner) => new SettingsWindow(this) { Owner = owner }.ShowDialog();

    public void ShowCatchBox(CatchRequest req, bool isPrivate) => new CatchWindow(req, isPrivate, Manager, Settings).Show();

    public void ShowVideoBox(VideoRequest video, ScreenRect? window, bool isPrivate) =>
        new CatchWindow(video, window, isPrivate, VideoRunner, Manager, Settings).Show();

    /// <summary>One picker per torrent: a second call for the same one brings the open picker to the front.</summary>
    public void ShowPicker(long id, IReadOnlyList<Aria2File> files)
    {
        if (_quitting) return;
        // A private row's picker shows its name and folder: while locked it stays in "Pick files", to open from Private later.
        if (Manager.Current.FirstOrDefault(s => s.Record.Id == id)?.Record is { IsPrivate: true } && !PrivateLock.IsUnlocked) return;
        if (_pickers.TryGetValue(id, out var open))
        {
            // Hidden only by the lock (its Private toggle was on): the PIN first. Cancel keeps it hidden, Private still on,
            // and the next unlock brings it back.
            if (!open.IsVisible && !PrivateLock.IsUnlocked)
            {
                if (!PinWindow.Unlock(null, PrivateLock)) return;
                if (_main != null) _main.ShowUnlocked(); else ShowHiddenPrivateWindows();
            }
            if (!open.IsVisible)
            {
                _hiddenPrivate.Remove(open);
                open.Show();
            }
            if (open.WindowState == WindowState.Minimized) open.WindowState = WindowState.Normal;
            open.Activate();
            return;
        }
        var r = Manager.Current.FirstOrDefault(s => s.Record.Id == id)?.Record;
        if (r == null) return; // dropped before the picker came up
        var w = new TorrentPickerWindow(id, r.FileName, r.Dir, r.IsPrivate, files, Manager, Settings);
        _pickers[id] = w;
        w.Closed += (_, _) => _pickers.Remove(id);
        w.Show();
    }

    /// <summary>A private download is waiting for its folder's drive. One dialog at a time; it names no download.</summary>
    private void ShowPrivateFolderMissing()
    {
        if (_folderDialogOpen || _quitting) return;
        _folderDialogOpen = true;
        try { GoatDialog.Problem(null, "The private folder isn't there", "Plug in its drive, then resume the download under Private."); }
        finally { _folderDialogOpen = false; }
    }

    public async Task PauseAllAsync()
    {
        foreach (var s in Manager.Current.Where(s => s.Record.Status is DownloadStatus.Queued or DownloadStatus.Downloading or DownloadStatus.Joining))
            await Manager.PauseAsync(s.Record.Id);
    }

    /// <summary>Folder first, so a folder that can't be made leaves no vault pointing at it.</summary>
    public void SavePrivateConfig(PrivateConfig c)
    {
        PrivateVault.PrepareFolder(c.Folder);
        Vault.Save(c);
        PrivateConfig = c;
        _main?.ShowPrivateNode();
    }

    /// <summary>Forgot PIN: new hash into the vault (PBKDF2 off the UI thread), then the cached config follows.</summary>
    public async Task ResetPrivatePinAsync(string newPin)
    {
        await Task.Run(() => Vault.ResetPin(newPin));
        PrivateConfig = Vault.Load();
    }

    /// <summary>
    /// True when private mode is set up. Otherwise asks first (unless <paramref name="ask"/> is false: Chris already
    /// asked for the setup), then runs the setup from the private-folder step. False: declined or not finished.
    /// </summary>
    public bool EnsurePrivateSetup(Window? owner = null, bool ask = true)
    {
        if (PrivateConfig != null) return true;
        if (ask && GoatDialog.Ask(owner, "Private mode isn't set up", "A private download needs private mode. Set it up now, or cancel.", null,
                new Choice("Set it up", ChoiceLook.Primary, IsDefault: true), new Choice("Cancel", IsCancel: true)) != 0)
            return false;
        var w = new SetupWindow(this, 2);
        if (owner is { IsLoaded: true }) w.Owner = owner;
        w.ShowDialog();
        return PrivateConfig != null;
    }

    public void SaveSettings(Settings s)
    {
        _settingsStore.Save(s);
        Settings = s;
        ApplyTheme(s.Theme);
    }

    /// <summary>
    /// Hands the engine settings to the running aria2 (affects running and new downloads). The download slots
    /// (MaxConcurrent) are set by the manager's next poll, which adds one per magnet getting info.
    /// </summary>
    public Task ApplyEngineSettingsAsync(Settings s) => _aria!.Client.ChangeGlobalOptionAsync(new Dictionary<string, string>
    {
        ["max-overall-download-limit"] = s.SpeedLimitKBps.ToString(System.Globalization.CultureInfo.InvariantCulture) + "K",
        ["split"] = s.Connections.ToString(System.Globalization.CultureInfo.InvariantCulture),
        ["max-connection-per-server"] = s.Connections.ToString(System.Globalization.CultureInfo.InvariantCulture),
    });

    public void ApplyTheme(string name)
    {
        var dict = new ResourceDictionary { Source = new Uri($"Themes/{(name == "Hayloft" ? "Hayloft" : "Dusk")}.xaml", UriKind.Relative) };
        Resources.MergedDictionaries[0] = dict;
        foreach (Window w in Windows) WindowLook.Apply(w);
    }

    public async void Quit()
    {
        if (_quitting) return;
        _quitting = true;
        _timer?.Stop();
        _updateTimer?.Stop();
        _lockTimer?.Stop();
        foreach (Window w in Windows) w.Hide();
        try { await ShutdownEnginesAsync(); }
        finally { Shutdown(); }
    }

    /// <summary>Every step runs even if an earlier one throws; the error still reaches the caller afterwards.</summary>
    private async Task ShutdownEnginesAsync()
    {
        try
        {
            if (_pipe != null) await _pipe.DisposeAsync();
            // yt-dlp keeps its .part files; unfinished video jobs start again next time.
            if (Manager != null) await Manager.StopVideosAsync();
        }
        finally
        {
            try
            {
                // Graceful aria2 shutdown writes the .aria2 control files, so everything resumes next time.
                if (_aria != null) await _aria.DisposeAsync();
            }
            finally
            {
                _store?.Dispose();
                Tray?.Dispose();
            }
        }
    }
}
