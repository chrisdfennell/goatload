using System.Net.Http;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using Goatload.Core;
using Goatload.Core.Downloads;
using Goatload.Core.Files;
using Goatload.Core.Ipc;
using Goatload.Core.Private;
using Goatload.Core.Ui;
using Goatload.Core.Video;

namespace Goatload.App;

/// <summary>
/// The box that pops up when the browser hands over a download: name, size, folder, Start / Later / Cancel.
/// For a video the size row becomes a quality list.
/// </summary>
public partial class CatchWindow : Window
{
    private static readonly HttpClient Http = new();
    private readonly CatchRequest? _req;
    private readonly VideoRequest? _video;
    private readonly VideoJobRunner? _runner;
    private readonly ScreenRect? _browser;
    private readonly DownloadManager _mgr;
    private readonly Settings _settings;
    private readonly CancellationTokenSource _probe = new();
    private bool _settingText, _nameEdited, _folderEdited, _categoryPicked;
    /// <summary>Asking the site for the file's real name and size; null when the browser knew both.</summary>
    private Task? _asking;
    private string _realName = "";

    public CatchWindow(CatchRequest req, bool isPrivate, DownloadManager mgr, Settings s) : this(mgr, s, req.Window, isPrivate)
    {
        _req = req;
        HostText.Text = (req.FinalUrl ?? req.Url).Host;
        SetRealName(new ProbeResult(null, null));
        SetSize(req.Size);
    }

    public CatchWindow(VideoRequest video, ScreenRect? window, bool isPrivate, VideoJobRunner runner, DownloadManager mgr, Settings s) : this(mgr, s, window, isPrivate)
    {
        _video = video;
        _runner = runner;
        Title = "Goatload: new video";
        HeadText.Text = "New video";
        HostText.Text = video.PageUrl.Host;
        SizeLabel.Text = "Quality";
        SizeText.Visibility = Visibility.Collapsed;
        QualityPanel.Visibility = Visibility.Visible;
        QualityBox.ItemsSource = new[] { YtDlpFormats.Best };
        QualityBox.SelectedIndex = 0;
        // A video is always one .mp4 in the Video folder; the category row has nothing to choose.
        CategoryLabel.Visibility = CategoryBox.Visibility = Visibility.Collapsed;
        SetName(DownloadManager.DefaultVideoName(video));
    }

    private CatchWindow(DownloadManager mgr, Settings s, ScreenRect? browser, bool isPrivate)
    {
        _mgr = mgr;
        _settings = s;
        _browser = browser;
        InitializeComponent();
        WindowLook.Attach(this);
        Mark.Data = GoatArt.Mark;
        CategoryBox.ItemsSource = Enum.GetValues<Category>();
        PrivateBox.IsChecked = isPrivate; // the caller has run the setup when private mode was missing
        Loaded += OnLoaded;
        Closed += (_, _) => _probe.Cancel();
    }

    private async void OnLoaded(object? sender, RoutedEventArgs e)
    {
        PlaceNearBrowser();
        Activate();
        NameBox.Focus();
        NameBox.Select(0, Path.GetFileNameWithoutExtension(NameBox.Text).Length);

        if (_video != null)
        {
            // Start works at once with whatever is picked; the list fills in when yt-dlp answers.
            var options = await _runner!.ProbeAsync(_video with { IsPrivate = PrivateBox.IsChecked == true }, _probe.Token);
            if (!IsLoaded) return;
            var picked = (QualityBox.SelectedItem as QualityOption)?.Height;
            QualityBox.ItemsSource = options;
            QualityBox.SelectedItem = options.FirstOrDefault(o => o.Height == picked) ?? options[0];
            QualityNote.Text = options.Count > 1 ? "" : "Goatload takes the best it finds.";
            return;
        }
        if (!NamePicker.Settled(_req!.FileName) || _req.Size == null) await (_asking = AskSiteAsync(_req));
    }

    private async Task AskSiteAsync(CatchRequest req)
    {
        var probe = await Probe.GetAsync(Http, req.FinalUrl ?? req.Url, MessageRouter.Headers(req), _probe.Token);
        if (!IsLoaded) return;
        SetRealName(probe);
        SetSize(req.Size ?? probe.Size);
    }

    /// <summary>A name typed meanwhile stays; Start asks when it has no ending.</summary>
    private void SetRealName(ProbeResult probe)
    {
        _realName = NamePicker.Pick(probe with { FinalUrl = probe.FinalUrl ?? _req!.FinalUrl }, _req!.Url, _req.FileName, _req.Mime);
        if (!_nameEdited) SetName(_realName);
        else SetCategory(Categorizer.For(NamePicker.WithExtensionOf(FileNames.Sanitize(NameBox.Text), _realName)));
    }

    private void PlaceNearBrowser()
    {
        // shortcut: assumes the browser's window bounds and WPF share one DPI scale; mixed-DPI setups may land off-centre.
        var scale = PresentationSource.FromVisual(this)?.CompositionTarget?.TransformToDevice.M11 ?? 1;
        var browser = _browser;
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
        SetCategory(_video != null ? Category.Video : Categorizer.For(name));
    }

    /// <summary>The category that goes with the name, unless Chris picked one himself.</summary>
    private void SetCategory(Category c)
    {
        if (_categoryPicked) return;
        CategoryBox.SelectedItem = c;
        _categoryPicked = false; // that was us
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

    private bool IsPrivate => PrivateBox.IsChecked == true;
    /// <summary>The App hides it while Private is locked.</summary>
    public bool ShowsPrivate => IsPrivate;

    private void CategoryBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        _categoryPicked = true;
        SetDefaultFolder();
    }

    private void PrivateBox_Changed(object sender, RoutedEventArgs e)
    {
        if (IsPrivate && !App.Current.EnsurePrivateSetup(this)) { PrivateBox.IsChecked = false; return; }
        SetDefaultFolder();
    }

    /// <summary>The category's folder, or the private folder when Private is on; a folder Chris typed stays.</summary>
    private void SetDefaultFolder()
    {
        if (_folderEdited || CategoryBox.SelectedItem is not Category c) return;
        _settingText = true;
        FolderBox.Text = PrivateRules.TargetDir(IsPrivate, App.Current.PrivateConfig?.Folder ?? "", _settings.FolderFor(c));
        if (IsPrivate && PrivateFolderCheck.DriveMissing(FolderBox.Text)) ShowError(App.PrivateFolderUnreachable);
        else ErrorText.Visibility = Visibility.Collapsed;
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
        if (_asking is { IsCompleted: false })
        {
            // Started before the site answered: without its answer the file could end up without its name and type.
            IsEnabled = false;
            SizeText.Text = "asking the site for the file's name...";
            await _asking;
            if (!IsLoaded) return; // closed meanwhile
            IsEnabled = true;
        }
        var name = FileNames.Sanitize(NameBox.Text);
        var keepName = false;
        if (_video == null)
        {
            if (_nameEdited && NamePicker.EndingQuestion(name, _realName) is { } question)
            {
                switch (AskEnding(question, name))
                {
                    case Ending.Add: name = question.WithEnding; break;
                    case Ending.Without: keepName = true; break;
                    default:
                        NameBox.Focus();
                        NameBox.SelectAll();
                        return;
                }
            }
            SetCategory(Categorizer.For(NamePicker.WithExtensionOf(name, _realName)));
        }
        var folder = FolderBox.Text.Trim();
        if (!Path.IsPathFullyQualified(folder))
        {
            ShowError("Pick a full folder path, like C:\\Users\\you\\Downloads.");
            return;
        }
        if (IsPrivate && PrivateFolderCheck.IsPublic(folder, KnownFolders.Downloads(), _settings))
        {
            ShowError(App.PrivateFolderPublic);
            return;
        }
        IsEnabled = false;
        try
        {
            if (_video != null)
            {
                await _mgr.AddVideoAsync(_video, name, folder, (QualityBox.SelectedItem as QualityOption)?.Height, start, IsPrivate);
            }
            else
            {
                var category = CategoryBox.SelectedItem is Category c ? c : Categorizer.For(name);
                await _mgr.AddAsync(MessageRouter.ToNewDownload(_req!, name, folder, category, IsPrivate, keepName), start);
            }
            Close();
        }
        catch (Exception ex)
        {
            IsEnabled = true;
            // A private add's error could name the file or the private folder.
            ShowError(IsPrivate ? "Couldn't add it. Check the folder and try again." : "Couldn't add it: " + ex.Message);
        }
    }

    private enum Ending { Back, Without, Add }

    private Ending AskEnding(EndingQuestion q, string name)
    {
        const string title = "This name has no ending";
        // A private name stays out of it: the dialog could still be up when Private locks and hides this box.
        var detail = IsPrivate ? null : name;
        if (q.Ending is { } ending)
            return GoatDialog.Ask(this, title, $"Windows uses the ending to know what opens a file. This is a {ending} file.", detail,
                new Choice("Cancel", IsCancel: true), new Choice("Save without it"), new Choice("Add " + ending, ChoiceLook.Primary, IsDefault: true)) switch
            { 2 => Ending.Add, 1 => Ending.Without, _ => Ending.Back };
        return GoatDialog.Ask(this, title, "Windows won't know how to open it.", detail,
            new Choice("Save anyway"), new Choice("Go back", ChoiceLook.Primary, IsDefault: true, IsCancel: true)) == 0 ? Ending.Without : Ending.Back;
    }

    private void ShowError(string text)
    {
        ErrorText.Text = text;
        ErrorText.Visibility = Visibility.Visible;
    }
}
