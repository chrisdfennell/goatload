using System.ComponentModel;
using System.Windows;
using System.Windows.Input;
using Goatload.Core;
using Goatload.Core.Aria2;
using Goatload.Core.Downloads;
using Goatload.Core.Files;
using Goatload.Core.Private;
using Goatload.Core.Torrents;

namespace Goatload.App;

/// <summary>
/// A torrent's file list: tick what to fetch, pick the folder, then Start / Later / Cancel.
/// Closing with the X (or Esc) only closes it: the torrent waits in "Pick files" until the picker is reopened.
/// </summary>
public partial class TorrentPickerWindow : Window
{
    private readonly long _id;
    private readonly IReadOnlyList<Aria2File> _files;
    private readonly TreeNode _root;
    private readonly DownloadManager _mgr;
    private readonly Settings _settings;
    private bool _busy, _done, _settingText, _folderEdited;

    /// <param name="jobDir">The paused job's folder: aria2's file paths are under it.</param>
    /// <param name="isPrivate">Added privately: Private starts on and stays on (a sealed row isn't made public here).</param>
    public TorrentPickerWindow(long id, string name, string jobDir, bool isPrivate, IReadOnlyList<Aria2File> files, DownloadManager mgr, Settings s)
    {
        _id = id;
        _files = files;
        _mgr = mgr;
        _settings = s;
        InitializeComponent();
        WindowLook.Attach(this);
        Mark.Data = GoatArt.Mark;
        _root = FileTree.Build(files, jobDir);
        Tree.ItemsSource = _root.Children;
        NameText.Text = name;
        CountText.Text = files.Count == 1 ? "1 file" : $"{files.Count} files";
        PrivateBox.IsChecked = isPrivate;
        PrivateBox.IsEnabled = !isPrivate;
        SetDefaultFolder();
        UpdateSelected();
        PreviewKeyDown += (_, e) => { if (e.Key == Key.Escape) Close(); };
        Loaded += (_, _) => Activate();
    }

    private bool IsPrivate => PrivateBox.IsChecked == true;
    /// <summary>The App hides it while Private is locked (a private row starts with the toggle on).</summary>
    public bool ShowsPrivate => IsPrivate;

    /// <summary>Private off and the Torrents folder back (a public row's picker reopened while locked).</summary>
    public void DropPrivate()
    {
        _folderEdited = false;
        PrivateBox.IsChecked = false;
    }

    private void PrivateBox_Changed(object sender, RoutedEventArgs e)
    {
        if (IsPrivate && !App.Current.EnsurePrivateSetup(this)) { PrivateBox.IsChecked = false; return; }
        SetDefaultFolder();
    }

    private void FolderBox_TextChanged(object sender, System.Windows.Controls.TextChangedEventArgs e)
    {
        if (!_settingText) _folderEdited = true;
    }

    /// <summary>The Torrents folder, or the private folder when Private is on; a folder Chris typed stays.</summary>
    private void SetDefaultFolder()
    {
        if (_folderEdited) return;
        _settingText = true;
        try
        {
            FolderBox.Text = PrivateRules.TargetDir(IsPrivate, App.Current.PrivateConfig?.Folder ?? "", _settings.FolderFor(Category.Torrents));
            ErrorText.Visibility = Visibility.Collapsed;
        }
        catch (Exception)
        {
            FolderBox.Text = ""; // never leave a public folder in the box for a private download
            ErrorText.Text = App.PrivateFolderUnreachable;
            ErrorText.Visibility = Visibility.Visible;
        }
        _settingText = false;
    }

    private void UpdateSelected()
    {
        var picked = FileTree.Selected(_root).ToHashSet();
        var size = _files.Where(f => picked.Contains(f.Index)).Sum(f => f.Length);
        SelectedText.Text = $"Selected: {Units.Size(size)} of {Units.Size(_root.Size)}";
        // aria2 can't add a torrent with no files, so Later needs a pick as much as Start does.
        StartButton.IsEnabled = LaterButton.IsEnabled = picked.Count > 0;
    }

    private void Check_Click(object sender, RoutedEventArgs e)
    {
        // The binding has already stored the box's new value; cascade it and fix the folders above.
        var node = (TreeNode)((FrameworkElement)sender).DataContext;
        FileTree.SetChecked(node, node.Checked == true);
        UpdateSelected();
    }

    private void Browse_Click(object sender, RoutedEventArgs e)
    {
        var dlg = new Microsoft.Win32.OpenFolderDialog { InitialDirectory = Directory.Exists(FolderBox.Text) ? FolderBox.Text : _settings.DownloadRoot };
        if (dlg.ShowDialog(this) == true) FolderBox.Text = dlg.FolderName;
    }

    private async void Start_Click(object sender, RoutedEventArgs e) => await AddAsync(start: true);
    private async void Later_Click(object sender, RoutedEventArgs e) => await AddAsync(start: false);
    private async void Cancel_Click(object sender, RoutedEventArgs e) =>
        await RunAsync(() => _mgr.CancelTorrentAsync(_id), "Couldn't drop the torrent");

    private async Task AddAsync(bool start)
    {
        var folder = FolderBox.Text.Trim();
        if (!Path.IsPathFullyQualified(folder))
        {
            GoatDialog.Problem(this, "Pick a folder", "Pick a full folder path, like C:\\Users\\you\\Downloads.");
            return;
        }
        var picked = FileTree.Selected(_root);
        await RunAsync(() => _mgr.StartTorrentAsync(_id, picked, folder, start, IsPrivate), "Couldn't add the torrent");
    }

    private async Task RunAsync(Func<Task> action, string problem)
    {
        _busy = true;
        IsEnabled = false;
        try { await action(); }
        catch (Exception ex)
        {
            // A private torrent's error could name it or the private folder.
            GoatDialog.Problem(this, problem, "It stays in the list, waiting for its files to be picked.", ShowsPrivate ? null : ex.Message);
            _busy = false;
            IsEnabled = true;
            return;
        }
        _done = true;
        Close();
    }

    protected override void OnClosing(CancelEventArgs e)
    {
        base.OnClosing(e);
        // The X (or Esc) starts and deletes nothing: the torrent waits in "Pick files" and the picker can reopen.
        // Only while a Start / Later / Cancel runs does it wait; that call closes the window when it's done.
        if (_busy && !_done && (Application.Current as App)?.Quitting != true) e.Cancel = true;
    }
}
