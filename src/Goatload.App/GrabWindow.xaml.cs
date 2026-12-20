using System.ComponentModel;
using System.Net.Http;
using System.Windows;
using System.Windows.Data;
using Goatload.Core;
using Goatload.Core.Downloads;
using Goatload.Core.Files;
using Goatload.Core.Grab;
using Goatload.Core.Private;

namespace Goatload.App;

/// <summary>
/// "Grab files from this page": lists every file a page links to, ticked except junk, with a filter and type chips.
/// Nothing is added until Download or Later; then each ticked file that's shown is its own download.
/// </summary>
public partial class GrabWindow : Window
{
    private static readonly HttpClient Http = new();

    public sealed class Row(GrabFile file) : INotifyPropertyChanged
    {
        private bool _checked = !file.Junk;
        public GrabFile File => file;
        public string Path => file.Path;
        public string Url => file.Url;
        public string Type => file.Type;
        public string SizeText => file.Size is { } s ? Units.Size(s) : "";
        public bool Checked
        {
            get => _checked;
            set { _checked = value; PropertyChanged?.Invoke(this, new(nameof(Checked))); }
        }
        public event PropertyChangedEventHandler? PropertyChanged;
    }

    public sealed class Chip(string type, int count)
    {
        public string Type => type;
        public string Label => $".{type}  {count}";
        public bool On { get; set; }
    }

    private readonly App _app;
    private readonly Uri _page;
    private readonly bool _isPrivate;
    private readonly CancellationTokenSource _closing = new();
    private List<Row> _rows = [];
    private List<Chip> _chips = [];
    private ListCollectionView? _view;
    private GrabPage? _scan;
    private bool _busy, _settingText, _folderEdited;

    public GrabWindow(App app, Uri page, bool isPrivate)
    {
        _app = app;
        _page = page;
        _isPrivate = isPrivate;
        InitializeComponent();
        WindowLook.Attach(this);
        Mark.Data = GoatArt.Mark;
        PageText.Text = page.OriginalString;
        PageText.ToolTip = page.OriginalString;
        SubfoldersBox.Visibility = ArchiveOrg.Item(page) != null ? Visibility.Collapsed : Visibility.Visible;
        Loaded += async (_, _) => await ScanAsync();
        Closed += (_, _) => _closing.Cancel();
    }

    /// <summary>The App hides it while Private is locked.</summary>
    public bool ShowsPrivate => _isPrivate;

    private async Task ScanAsync()
    {
        _busy = true;
        List.ItemsSource = null;
        StatusText.Text = "Reading the page…";
        StatusText.Visibility = Visibility.Visible;
        UpdateSelected();
        try
        {
            _scan = await Grabber.ScanAsync(Http, _page, null, SubfoldersBox.IsChecked == true, _closing.Token);
        }
        catch (GrabException e)
        {
            _busy = false;
            StatusText.Text = e.Message;
            UpdateSelected();
            return;
        }
        catch (OperationCanceledException) { return; } // closed while reading

        _busy = false;
        PageText.Text = _scan.Title == _page.OriginalString ? _page.OriginalString : $"{_scan.Title}  ·  {_page.OriginalString}";
        _rows = [.. _scan.Files.Select(f => new Row(f))];
        _chips = [.. _rows.Where(r => !r.File.Extra && r.Type.Length > 0).GroupBy(r => r.Type).OrderByDescending(g => g.Count()).ThenBy(g => g.Key)
            .Take(12).Select(g => new Chip(g.Key, g.Count()))];
        Chips.ItemsSource = _chips.Count > 1 ? _chips : null;
        ExtrasBox.Visibility = _rows.Any(r => r.File.Extra) ? Visibility.Visible : Visibility.Collapsed;
        _view = new ListCollectionView(_rows) { Filter = o => Shows((Row)o) };
        List.ItemsSource = _view;
        StatusText.Visibility = Visibility.Collapsed;
        SetDefaultFolder();
        UpdateSelected();
    }

    private bool Shows(Row r)
    {
        if (r.File.Extra && ExtrasBox.IsChecked != true) return false;
        var on = _chips.Where(c => c.On).Select(c => c.Type).ToList();
        if (on.Count > 0 && !on.Contains(r.Type)) return false;
        var text = FilterBox.Text.Trim();
        return text.Length == 0 || r.Path.Contains(text, StringComparison.OrdinalIgnoreCase);
    }

    private List<Row> Shown => _view == null ? [] : [.. _view.Cast<Row>()];
    private List<Row> Picked => [.. Shown.Where(r => r.Checked)];

    private void UpdateSelected()
    {
        var shown = Shown;
        var picked = shown.Where(r => r.Checked).ToList();
        var files = _rows.Count(r => !r.File.Extra || ExtrasBox.IsChecked == true);
        CountText.Text = _scan == null ? "" : files == 1 ? "1 file" : $"{files:N0} files";
        var known = picked.Where(r => r.File.Size != null).ToList();
        var unknown = picked.Count - known.Count;
        SelectedText.Text = _scan == null ? ""
            : $"Ticked: {picked.Count:N0} of {shown.Count:N0} shown"
              + (known.Count > 0 ? $", {Units.Size(known.Sum(r => r.File.Size!.Value))}" : "")
              + (unknown > 0 ? $" ({unknown:N0} of unknown size)" : "")
              + (_scan.Capped ? $". The page links to more than {Grabber.MaxFiles:N0} files; only the first {Grabber.MaxFiles:N0} are listed." : "");
        AllBox.IsChecked = shown.Count > 0 && picked.Count == shown.Count ? true : picked.Count == 0 ? false : null;
        StartButton.Content = picked.Count == 1 ? "Download 1 file" : $"Download {picked.Count:N0} files";
        StartButton.IsEnabled = LaterButton.IsEnabled = !_busy && picked.Count > 0;
        SubfoldersBox.IsEnabled = !_busy;
    }

    private void Refilter()
    {
        _view?.Refresh();
        UpdateSelected();
    }

    private void FilterBox_TextChanged(object sender, System.Windows.Controls.TextChangedEventArgs e) => Refilter();
    private void Filter_Click(object sender, RoutedEventArgs e) => Refilter();
    private void Check_Click(object sender, RoutedEventArgs e) => UpdateSelected();
    private async void Subfolders_Click(object sender, RoutedEventArgs e) => await ScanAsync();

    private void All_Click(object sender, RoutedEventArgs e)
    {
        var shown = Shown;
        var tick = shown.Any(r => !r.Checked);
        foreach (var r in shown) r.Checked = tick;
        UpdateSelected();
    }

    private void FolderBox_TextChanged(object sender, System.Windows.Controls.TextChangedEventArgs e)
    {
        if (!_settingText) _folderEdited = true;
    }

    /// <summary>A folder named after the item or page, in the download folder (the private one for a private site); a folder Chris typed stays.</summary>
    private void SetDefaultFolder()
    {
        if (_folderEdited || _scan == null) return;
        _settingText = true;
        FolderBox.Text = Path.Combine(PrivateRules.TargetDir(_isPrivate, _app.PrivateConfig?.Folder ?? "", _app.Settings.DownloadRoot), _scan.Folder);
        _settingText = false;
    }

    private void Browse_Click(object sender, RoutedEventArgs e)
    {
        var dlg = new Microsoft.Win32.OpenFolderDialog { InitialDirectory = Directory.Exists(FolderBox.Text) ? FolderBox.Text : _app.Settings.DownloadRoot };
        if (dlg.ShowDialog(this) == true) FolderBox.Text = dlg.FolderName;
    }

    private void Cancel_Click(object sender, RoutedEventArgs e) => Close();
    private async void Start_Click(object sender, RoutedEventArgs e) => await AddAsync(start: true);
    private async void Later_Click(object sender, RoutedEventArgs e) => await AddAsync(start: false);

    private async Task AddAsync(bool start)
    {
        var folder = FolderBox.Text.Trim();
        if (!Path.IsPathFullyQualified(folder)) { ShowError("Pick a full folder path, like C:\\Users\\you\\Downloads\\Goatload\\item."); return; }
        if (_isPrivate && PrivateFolderCheck.IsPublic(folder, KnownFolders.Downloads(), _app.Settings)) { ShowError(App.PrivateFolderPublic); return; }

        var picked = Picked;
        _busy = true;
        IsEnabled = false;
        var added = 0;
        try
        {
            foreach (var r in picked)
            {
                var (dir, name) = Grabber.Target(folder, r.File);
                await _app.Manager.AddAsync(new NewDownload(r.Url, null, _page.OriginalString, name, dir, Categorizer.For(name), null, _isPrivate), start);
                added++;
                r.Checked = false; // so a retry after a failure adds only the rest
            }
        }
        catch (Exception ex)
        {
            // The ones already added stay in the list; say how far it got. A private one's error could name its folder.
            GoatDialog.Problem(this, "Goatload couldn't add them all",
                $"{added:N0} of {picked.Count:N0} were added. The rest are still ticked: try again.", _isPrivate ? null : ex.Message);
            _busy = false;
            IsEnabled = true;
            UpdateSelected();
            return;
        }
        Close();
    }

    private void ShowError(string text)
    {
        ErrorText.Text = text;
        ErrorText.Visibility = Visibility.Visible;
    }
}
