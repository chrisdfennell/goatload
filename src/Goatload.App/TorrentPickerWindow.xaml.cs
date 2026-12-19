using System.ComponentModel;
using System.Windows;
using System.Windows.Input;
using Goatload.Core;
using Goatload.Core.Aria2;
using Goatload.Core.Downloads;
using Goatload.Core.Files;
using Goatload.Core.Torrents;

namespace Goatload.App;

/// <summary>
/// A torrent's file list: tick what to fetch, pick the folder, then Start / Later / Cancel.
/// Closing with the X counts as Later, so a torrent is never lost.
/// </summary>
public partial class TorrentPickerWindow : Window
{
    private readonly long _id;
    private readonly IReadOnlyList<Aria2File> _files;
    private readonly TreeNode _root;
    private readonly DownloadManager _mgr;
    private readonly Settings _settings;
    private bool _busy, _done;

    /// <param name="jobDir">The paused job's folder: aria2's file paths are under it.</param>
    public TorrentPickerWindow(long id, string name, string jobDir, IReadOnlyList<Aria2File> files, DownloadManager mgr, Settings s)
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
        FolderBox.Text = s.FolderFor(Category.Torrents);
        UpdateSelected();
        PreviewKeyDown += (_, e) => { if (e.Key == Key.Escape) Close(); };
        Loaded += (_, _) => Activate();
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
        await RunAsync(() => _mgr.CancelTorrentAsync(_id), "Couldn't drop the torrent", closeOnError: false);

    private async Task AddAsync(bool start)
    {
        var folder = FolderBox.Text.Trim();
        if (!Path.IsPathFullyQualified(folder))
        {
            GoatDialog.Problem(this, "Pick a folder", "Pick a full folder path, like C:\\Users\\you\\Downloads.");
            return;
        }
        var picked = FileTree.Selected(_root);
        await RunAsync(() => _mgr.StartTorrentAsync(_id, picked, folder, start), "Couldn't add the torrent", closeOnError: false);
    }

    private async Task RunAsync(Func<Task> action, string problem, bool closeOnError)
    {
        _busy = true;
        IsEnabled = false;
        try { await action(); }
        catch (Exception ex)
        {
            GoatDialog.Problem(this, problem, "It stays in the list, waiting for its files to be picked.", ex.Message);
            if (!closeOnError)
            {
                _busy = false;
                IsEnabled = true;
                return;
            }
        }
        _done = true;
        Close();
    }

    protected override void OnClosing(CancelEventArgs e)
    {
        base.OnClosing(e);
        if (_done || (Application.Current as App)?.Quitting == true) return;
        if (_busy)
        {
            e.Cancel = true; // the running Start / Later / Cancel closes the window when it's done
            return;
        }
        // The X is Later. With nothing picked or no usable folder the torrent simply stays in "Pick files".
        var folder = FolderBox.Text.Trim();
        var picked = FileTree.Selected(_root);
        if (picked.Count == 0 || !Path.IsPathFullyQualified(folder)) return;
        e.Cancel = true;
        // Deferred: Close() can't be called again from inside Closing.
        Dispatcher.BeginInvoke(() => RunAsync(() => _mgr.StartTorrentAsync(_id, picked, folder, start: false), "Couldn't add the torrent", closeOnError: true));
    }
}
