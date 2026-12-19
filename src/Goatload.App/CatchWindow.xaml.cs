using System.Net.Http;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using Goatload.Core;
using Goatload.Core.Downloads;
using Goatload.Core.Files;
using Goatload.Core.Ipc;
using Goatload.Core.Ui;

namespace Goatload.App;

/// <summary>The box that pops up when the browser hands over a download: name, size, folder, Start / Later / Cancel.</summary>
public partial class CatchWindow : Window
{
    private static readonly HttpClient Http = new();
    private readonly CatchRequest _req;
    private readonly DownloadManager _mgr;
    private readonly Settings _settings;
    private readonly CancellationTokenSource _probe = new();
    private bool _settingText, _nameEdited, _folderEdited;

    public CatchWindow(CatchRequest req, DownloadManager mgr, Settings s)
    {
        _req = req;
        _mgr = mgr;
        _settings = s;
        InitializeComponent();
        WindowLook.Attach(this);
        Mark.Data = GoatArt.Mark;
        HostText.Text = (req.FinalUrl ?? req.Url).Host;
        CategoryBox.ItemsSource = Enum.GetValues<Category>();

        SetName(req.FileName ?? FileNames.FromUrl(req.FinalUrl ?? req.Url));
        SetSize(req.Size);
        Loaded += OnLoaded;
        Closed += (_, _) => _probe.Cancel();
    }

    private async void OnLoaded(object? sender, RoutedEventArgs e)
    {
        PlaceNearBrowser();
        Activate();
        NameBox.Focus();
        NameBox.Select(0, Path.GetFileNameWithoutExtension(NameBox.Text).Length);

        if (_req.FileName == null || _req.Size == null)
        {
            var probe = await Probe.GetAsync(Http, _req.FinalUrl ?? _req.Url, MessageRouter.Headers(_req), _probe.Token);
            if (!IsLoaded) return;
            if (_req.FileName == null && probe.FileName != null && !_nameEdited) SetName(probe.FileName);
            if (_req.Size == null) SetSize(probe.Size);
        }
    }

    private void PlaceNearBrowser()
    {
        // shortcut: assumes the browser's window bounds and WPF share one DPI scale; mixed-DPI setups may land off-centre.
        var scale = PresentationSource.FromVisual(this)?.CompositionTarget?.TransformToDevice.M11 ?? 1;
        var browser = _req.Window;
        var screen = browser is { } b
            ? System.Windows.Forms.Screen.FromPoint(new System.Drawing.Point((int)((b.X + b.Width / 2) * scale), (int)((b.Y + b.Height / 2) * scale)))
            : System.Windows.Forms.Screen.PrimaryScreen!;
        var wa = screen.WorkingArea;
        var work = new ScreenRect(wa.X / scale, wa.Y / scale, wa.Width / scale, wa.Height / scale);
        var (x, y) = Placement.CenterOn(browser ?? work, work, ActualWidth, ActualHeight);
        Left = x;
        Top = y;
    }

    private void SetName(string name)
    {
        _settingText = true;
        NameBox.Text = name;
        _settingText = false;
        CategoryBox.SelectedItem = Categorizer.For(name);
    }

    private void SetSize(long? size) => SizeText.Text = size is { } s ? Units.Size(s) : "size unknown";

    private void NameBox_TextChanged(object sender, TextChangedEventArgs e)
    {
        if (!_settingText) _nameEdited = true;
    }

    private void FolderBox_TextChanged(object sender, TextChangedEventArgs e)
    {
        if (!_settingText) _folderEdited = true;
    }

    private void CategoryBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_folderEdited || CategoryBox.SelectedItem is not Category c) return;
        _settingText = true;
        FolderBox.Text = _settings.FolderFor(c);
        _settingText = false;
    }

    private void Browse_Click(object sender, RoutedEventArgs e)
    {
        var dlg = new Microsoft.Win32.OpenFolderDialog { InitialDirectory = Directory.Exists(FolderBox.Text) ? FolderBox.Text : _settings.DownloadRoot };
        if (dlg.ShowDialog(this) == true) FolderBox.Text = dlg.FolderName;
    }

    private void Cancel_Click(object sender, RoutedEventArgs e) => Close();
    private async void Start_Click(object sender, RoutedEventArgs e) => await AddAsync(start: true);
    private async void Later_Click(object sender, RoutedEventArgs e) => await AddAsync(start: false);

    private async Task AddAsync(bool start)
    {
        var name = FileNames.Sanitize(NameBox.Text);
        var folder = FolderBox.Text.Trim();
        if (!Path.IsPathFullyQualified(folder))
        {
            ShowError("Pick a full folder path, like C:\\Users\\you\\Downloads.");
            return;
        }
        IsEnabled = false;
        try
        {
            var category = CategoryBox.SelectedItem is Category c ? c : Categorizer.For(name);
            await _mgr.AddAsync(MessageRouter.ToNewDownload(_req, name, folder, category), start);
            Close();
        }
        catch (Exception ex)
        {
            IsEnabled = true;
            ShowError("Couldn't add it: " + ex.Message);
        }
    }

    private void ShowError(string text)
    {
        ErrorText.Text = text;
        ErrorText.Visibility = Visibility.Visible;
    }
}
