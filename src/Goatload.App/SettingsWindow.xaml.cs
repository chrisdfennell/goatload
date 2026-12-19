using System.Diagnostics;
using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using Goatload.Core;
using Goatload.Core.Files;
using Goatload.Core.Private;
using Goatload.Core.Setup;
using Microsoft.Win32;

namespace Goatload.App;

public partial class SettingsWindow : Window
{
    private static readonly (string Value, string Label)[] Themes = [("Dusk", "Dusk (dark)"), ("Hayloft", "Hayloft (light)")];
    private readonly App _app;
    private readonly Settings _start;
    private readonly Dictionary<Category, TextBox> _folders = [];
    private bool _saved, _busy, _privateShown;

    public SettingsWindow(App app)
    {
        _app = app;
        _start = app.Settings;
        InitializeComponent();
        WindowLook.Attach(this);
        Mark.Data = GoatArt.Mark;

        var s = _start;
        RootBox.Text = s.DownloadRoot;
        var row = 1;
        foreach (var c in Enum.GetValues<Category>())
        {
            FolderGrid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            var label = new TextBlock { Text = c.ToString(), Style = (Style)FindResource("Field") };
            var box = new TextBox { Text = s.CategoryFolders.GetValueOrDefault(c, c.ToString()) };
            Grid.SetRow(label, row);
            Grid.SetRow(box, row);
            Grid.SetColumn(box, 1);
            FolderGrid.Children.Add(label);
            FolderGrid.Children.Add(box);
            _folders[c] = box;
            row++;
        }
        ConnectionsBox.Text = s.Connections.ToString(CultureInfo.InvariantCulture);
        ConcurrentBox.Text = s.MaxConcurrent.ToString(CultureInfo.InvariantCulture);
        SpeedBox.Text = s.SpeedLimitKBps.ToString(CultureInfo.InvariantCulture);
        MinSizeBox.Text = (s.MinCatchBytes / 1048576.0).ToString("0.##", CultureInfo.InvariantCulture);
        ExcludedBox.Text = string.Join(", ", s.ExcludedExts);
        CatchBoxCheck.IsChecked = s.ShowCatchBox;
        AutostartCheck.IsChecked = Autostart.IsOn(Registry.CurrentUser);
        SeedRadio.IsChecked = s.SeedRatio != null;
        StopRadio.IsChecked = s.SeedRatio == null;
        RatioBox.Text = (s.SeedRatio ?? 1.0).ToString("0.0##", CultureInfo.InvariantCulture);
        PortBox.Text = s.BtPort.ToString(CultureInfo.InvariantCulture);
        ShowHandlerState();
        ThemeBox.ItemsSource = Themes.Select(t => t.Label).ToList();
        ThemeBox.SelectedIndex = Math.Max(0, Array.FindIndex(Themes, t => t.Value == s.Theme));
        foreach (var pb in new[] { OldPinBox, NewPinBox, NewPinAgainBox }) PinWindow.DigitsOnly(pb);
        ShowPrivate();
        _app.PrivateLock.Locked += ShowPrivate;
        Closing += (_, e) => e.Cancel |= _busy; // not while the PIN is checked
        Closed += (_, _) =>
        {
            _app.PrivateLock.Locked -= ShowPrivate;
            OldPinBox.Clear();
            NewPinBox.Clear();
            NewPinAgainBox.Clear();
            if (!_saved) _app.ApplyTheme(_start.Theme);
        };
    }

    /// <summary>The Private section holds its fields only while unlocked; on lock it empties and collapses.</summary>
    private void ShowPrivate()
    {
        var c = _app.PrivateConfig;
        _privateShown = c != null && _app.PrivateLock.IsUnlocked;
        PrivatePanel.Visibility = _privateShown ? Visibility.Visible : Visibility.Collapsed;
        PrivateLockedText.Visibility = _privateShown ? Visibility.Collapsed : Visibility.Visible;
        if (c == null) PrivateLockedText.Text = "Set up private mode from Private in the main window.";
        SitesBox.Text = _privateShown ? string.Join(Environment.NewLine, c!.Sites) : "";
        PrivateFolderBox.Text = _privateShown ? c!.Folder : "";
        SitesError.Visibility = Visibility.Collapsed;
        if (!_privateShown) ErrorText.Text = "";
        OldPinBox.Clear();
        NewPinBox.Clear();
        NewPinAgainBox.Clear();
    }

    /// <summary>The PIN change's own checks (the old PIN is verified later, off the UI thread); null when fine or unchanged.</summary>
    private string? PinChangeError()
    {
        if (OldPinBox.Password.Length + NewPinBox.Password.Length + NewPinAgainBox.Password.Length == 0) return null;
        if (OldPinBox.Password.Length == 0) return "Type the old PIN to change it.";
        if (!PinHash.IsValidPin(NewPinBox.Password)) return "The new PIN is 4 to 8 digits.";
        return NewPinBox.Password == NewPinAgainBox.Password ? null : "The two new PINs don't match.";
    }

    private string SelectedTheme => Themes[Math.Max(0, ThemeBox.SelectedIndex)].Value;

    // Live preview; Cancel puts the saved theme back.
    private void ThemeBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (IsLoaded) _app.ApplyTheme(SelectedTheme);
    }

    private void BrowseRoot_Click(object sender, RoutedEventArgs e) => Browse(RootBox);
    private void BrowsePrivate_Click(object sender, RoutedEventArgs e) => Browse(PrivateFolderBox);

    private void Browse(TextBox box)
    {
        var dlg = new OpenFolderDialog { InitialDirectory = Directory.Exists(box.Text.Trim()) ? box.Text.Trim() : null };
        if (dlg.ShowDialog(this) == true) box.Text = dlg.FolderName;
    }

    private void ShowHandlerState()
    {
        var state = Handlers.State(Registry.CurrentUser, Environment.ProcessPath!);
        HandlerOurs.Visibility = state == HandlerState.Ours ? Visibility.Visible : Visibility.Collapsed;
        HandlerOther.Visibility = state == HandlerState.Ours ? Visibility.Collapsed : Visibility.Visible;
        HandlerNote.Text = state == HandlerState.TakenByOther
            ? "Another app opens them now. Windows asks you to pick Goatload in Default apps."
            : "Nothing opens them with Goatload yet.";
    }

    // Only on this click: nothing registers by itself. Windows guards the user's choice, so its own page takes over from there.
    private void ClaimHandlers_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            Handlers.Register(Registry.CurrentUser, Environment.ProcessPath!);
            Program.AssociationsChanged();
            if (Handlers.State(Registry.CurrentUser, Environment.ProcessPath!) == HandlerState.TakenByOther)
                Process.Start(new ProcessStartInfo("ms-settings:defaultapps") { UseShellExecute = true });
        }
        catch (Exception ex) when (ex is UnauthorizedAccessException or IOException or System.Security.SecurityException or System.ComponentModel.Win32Exception)
        {
            ErrorText.Text = "Couldn't register Goatload for torrents: " + ex.Message;
        }
        ShowHandlerState();
    }

    private void Cancel_Click(object sender, RoutedEventArgs e) => Close();

    private async void Save_Click(object sender, RoutedEventArgs e)
    {
        string? error = null;
        int Int(TextBox b, int min, int max, string what)
        {
            if (int.TryParse(b.Text.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var v) && v >= min && v <= max) return v;
            error ??= $"{what} must be a whole number from {min} to {max}.";
            return min;
        }

        var root = RootBox.Text.Trim();
        if (!Path.IsPathFullyQualified(root)) error = "The download root needs a full path, like D:\\Downloads\\Goatload.";
        var connections = Int(ConnectionsBox, 1, 16, "Connections per file");
        var concurrent = Int(ConcurrentBox, 1, 10, "Downloads at once");
        var speed = Int(SpeedBox, 0, 10_000_000, "Speed limit");
        if (!double.TryParse(MinSizeBox.Text.Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out var minMb) || minMb < 0)
            error ??= "Skip-under size must be a number of MB (0 catches everything).";
        double? ratio = null;
        if (SeedRadio.IsChecked == true)
        {
            if (double.TryParse(RatioBox.Text.Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out var r) && r >= 0.1 && r <= 100) ratio = r;
            else error ??= "Seed ratio must be a number from 0.1 to 100, like 1.0.";
        }
        var btPort = Int(PortBox, 1024, 65535, "BitTorrent port");
        if (error != null) { ErrorText.Text = error; return; }
        var folders = _folders.ToDictionary(kv => kv.Key, kv => string.IsNullOrWhiteSpace(kv.Value.Text) ? kv.Key.ToString() : kv.Value.Text.Trim());
        var placed = _start with { DownloadRoot = root, CategoryFolders = folders };
        // Locked too: a new category folder must never take in the private folder (nor sit inside it).
        if (!_privateShown && _app.PrivateConfig is { } locked && PrivateFolderCheck.Problem(locked.Folder, KnownFolders.Downloads(), placed) != null)
        {
            ErrorText.Text = "Keep the download and category folders apart from the private folder.";
            return;
        }

        // Private: only while its section shows (it empties when the lock closes, so there'd be nothing to save).
        var priv = _privateShown ? _app.PrivateConfig : null;
        if (priv != null)
        {
            var (sites, bad) = PrivateSites.ParseLines(SitesBox.Text);
            SitesError.Text = SetupWindow.BadSitesText(bad) ?? "";
            SitesError.Visibility = bad.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
            var folder = PrivateFolderBox.Text.Trim();
            error = bad.Count > 0 ? "Fix the private sites marked in red."
                : !Path.IsPathFullyQualified(folder) ? "The private folder needs a full path, like D:\\Goatload Private."
                : PrivateFolderCheck.Problem(folder, KnownFolders.Downloads(), placed) ?? PinChangeError();
            if (error != null) { ErrorText.Text = error; return; }
            priv = priv with { Folder = folder, Sites = sites };
            if (NewPinBox.Password.Length > 0)
            {
                var (oldPin, newPin, current) = (OldPinBox.Password, NewPinBox.Password, priv.Pin);
                _busy = true;
                IsEnabled = false;
                try
                {
                    // 600k PBKDF2 rounds each: off the UI thread.
                    if (!await Task.Run(() => current.Verify(oldPin))) error = "The old PIN isn't right.";
                    else priv = priv with { Pin = await Task.Run(() => PinHash.Create(newPin)) };
                }
                finally
                {
                    _busy = false;
                    IsEnabled = true;
                }
                if (error != null) { ErrorText.Text = error; OldPinBox.Clear(); return; }
            }
        }

        // A new port only takes once aria2 starts again.
        var restart = false;
        if (btPort != _start.BtPort)
        {
            var answer = GoatDialog.Ask(this, "Restart the download engine?",
                "The new BitTorrent port works once the engine starts again. Running downloads stop for a moment and carry on where they were.",
                null,
                new Choice("Cancel", IsCancel: true),
                new Choice("At next start"),
                new Choice("Restart now", ChoiceLook.Primary, IsDefault: true));
            if (answer is not (1 or 2)) return;
            restart = answer == 2;
        }

        var s = _start with
        {
            DownloadRoot = root,
            CategoryFolders = folders,
            Connections = connections,
            MaxConcurrent = concurrent,
            SpeedLimitKBps = speed,
            MinCatchBytes = (long)(minMb * 1048576),
            ExcludedExts = Settings.ParseTypeList(ExcludedBox.Text),
            ShowCatchBox = CatchBoxCheck.IsChecked == true,
            StartWithWindows = AutostartCheck.IsChecked == true,
            Theme = SelectedTheme,
            SeedRatio = ratio,
            BtPort = btPort,
        };

        IsEnabled = false;
        if (priv != null)
        {
            try { _app.SavePrivateConfig(priv); }
            catch (Exception)
            {
                IsEnabled = true;
                ErrorText.Text = "Couldn't save the private settings."; // not the exception's text: it names the private folder
                return;
            }
        }
        try
        {
            _app.SaveSettings(s);
            Autostart.Set(Registry.CurrentUser, s.StartWithWindows, Environment.ProcessPath!);
            await _app.ApplyEngineSettingsAsync(s);
            _saved = true;
        }
        catch (Exception ex)
        {
            IsEnabled = true;
            ErrorText.Text = "Couldn't save: " + ex.Message;
            return;
        }
        if (restart)
        {
            try { await _app.RestartEngineAsync(); }
            catch (Exception ex)
            {
                GoatDialog.Problem(this, "The download engine didn't start again",
                    "Your settings are saved. Quit Goatload from the tray and start it again; downloads carry on from where they were.", ex.Message);
            }
        }
        Close();
    }
}
