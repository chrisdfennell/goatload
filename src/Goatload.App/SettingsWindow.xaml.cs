using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using Goatload.Core;
using Goatload.Core.Files;
using Goatload.Core.Setup;
using Microsoft.Win32;

namespace Goatload.App;

public partial class SettingsWindow : Window
{
    private static readonly (string Value, string Label)[] Themes = [("Dusk", "Dusk (dark)"), ("Hayloft", "Hayloft (light)")];
    private readonly App _app;
    private readonly Settings _start;
    private readonly Dictionary<Category, TextBox> _folders = [];
    private bool _saved;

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
        ThemeBox.ItemsSource = Themes.Select(t => t.Label).ToList();
        ThemeBox.SelectedIndex = Math.Max(0, Array.FindIndex(Themes, t => t.Value == s.Theme));
        Closed += (_, _) => { if (!_saved) _app.ApplyTheme(_start.Theme); };
    }

    private string SelectedTheme => Themes[Math.Max(0, ThemeBox.SelectedIndex)].Value;

    // Live preview; Cancel puts the saved theme back.
    private void ThemeBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (IsLoaded) _app.ApplyTheme(SelectedTheme);
    }

    private void BrowseRoot_Click(object sender, RoutedEventArgs e)
    {
        var dlg = new OpenFolderDialog { InitialDirectory = Directory.Exists(RootBox.Text) ? RootBox.Text : null };
        if (dlg.ShowDialog(this) == true) RootBox.Text = dlg.FolderName;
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
        if (error != null) { ErrorText.Text = error; return; }

        var s = _start with
        {
            DownloadRoot = root,
            CategoryFolders = _folders.ToDictionary(kv => kv.Key, kv => string.IsNullOrWhiteSpace(kv.Value.Text) ? kv.Key.ToString() : kv.Value.Text.Trim()),
            Connections = connections,
            MaxConcurrent = concurrent,
            SpeedLimitKBps = speed,
            MinCatchBytes = (long)(minMb * 1048576),
            ExcludedExts = Settings.ParseTypeList(ExcludedBox.Text),
            ShowCatchBox = CatchBoxCheck.IsChecked == true,
            StartWithWindows = AutostartCheck.IsChecked == true,
            Theme = SelectedTheme,
        };

        IsEnabled = false;
        try
        {
            _app.SaveSettings(s);
            Autostart.Set(Registry.CurrentUser, s.StartWithWindows, Environment.ProcessPath!);
            await _app.ApplyEngineSettingsAsync(s);
            _saved = true;
            Close();
        }
        catch (Exception ex)
        {
            IsEnabled = true;
            ErrorText.Text = "Couldn't save: " + ex.Message;
        }
    }
}
