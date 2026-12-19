using System.ComponentModel;
using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shapes;
using System.Windows.Shell;
using Goatload.Core.Downloads;
using Goatload.Core.Private;
using Goatload.Core.Setup;
using Goatload.Core.Store;

namespace Goatload.App;

public partial class MainWindow : Window
{
    private readonly App _app;
    public MainViewModel Model { get; } = new();
    /// <summary>The sidebar item to go back to when the Private node is picked but stays locked.</summary>
    private ListBoxItem? _lastView;

    public MainWindow(App app)
    {
        _app = app;
        InitializeComponent();
        DataContext = Model;
        GoatMark.Data = GoatArt.Mark;
        EmptyGoat.Data = GoatArt.Mark;
        WindowLook.Attach(this);
        Model.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(MainViewModel.AnyActive))
                TaskbarItemInfo.ProgressState = Model.AnyActive ? TaskbarItemProgressState.Normal : TaskbarItemProgressState.None;
            if (e.PropertyName is nameof(MainViewModel.Selected) or nameof(MainViewModel.TotalSpeed)) RefreshLog();
        };
        InputBindings.Add(new KeyBinding(new RelayCommand(() => _app.ShowAddUrl()), Key.N, ModifierKeys.Control));

        // Relock on minimize and on any hide (closing to the tray included).
        StateChanged += (_, _) => { if (WindowState == WindowState.Minimized) _app.PrivateLock.Lock(); };
        IsVisibleChanged += (_, _) => { if (!IsVisible) _app.PrivateLock.Lock(); };
        _app.PrivateLock.Locked += OnPrivateLocked;
        ShowPrivateNode();
    }

    private void OnPrivateLocked()
    {
        Model.PrivateUnlocked = false; // drops a private selection, so the details pane empties
        if (Model.SelectedView == "Private") Sidebar.SelectedItem = AllItem;
        ShowPrivateNode();
    }

    /// <summary>Lock glyph and label: open while unlocked, closed while locked, an offer to set up when there's no PIN yet.</summary>
    public void ShowPrivateNode()
    {
        var unlocked = Model.PrivateUnlocked;
        PrivateGlyph.Data = (Geometry)FindResource(unlocked ? "IconUnlock" : "IconLock");
        PrivateGlyph.SetResourceReference(Shape.FillProperty, unlocked ? "Hay" : "TextDim");
        PrivateLabel.Text = _app.PrivateConfig == null ? "Set up private mode" : "Private";
    }

    // Closing the window keeps Goatload in the tray.
    protected override void OnClosing(CancelEventArgs e)
    {
        e.Cancel = true;
        Hide();
    }

    private void RefreshLog()
    {
        var row = Model.Selected;
        var lines = row == null ? [] : Notices.LogLinesFor(row.Record, _app.Manager.Notes(row.Id), _app.Aria2Output,
            _app.Manager.GidOf(row.Id), Model.PrivateUnlocked);
        var text = string.Join(Environment.NewLine, lines);
        if (LogBox.Text != text) LogBox.Text = text;
    }

    private void Sidebar_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (Sidebar.SelectedItem is not ListBoxItem { Tag: string view } item) return;
        if (view != "Private" || _app.PrivateLock.IsUnlocked)
        {
            _lastView = item;
            Model.SelectedView = view;
            return;
        }
        // Locked (or not set up): the list stays on the previous view; the prompt runs once this selection change is done.
        Dispatcher.BeginInvoke(() =>
        {
            Sidebar.SelectedItem = _lastView ?? AllItem;
            if (_app.PrivateConfig == null) _app.EnsurePrivateSetup(this, ask: false);
            else if (PinWindow.Unlock(this, _app.PrivateLock))
            {
                ShowUnlocked();
                return;
            }
            ShowPrivateNode();
        });
    }

    /// <summary>After a PIN unlock (the sidebar or a hidden private picker): Private opens and the boxes the lock hid come back.</summary>
    public void ShowUnlocked()
    {
        Model.PrivateUnlocked = true;
        Sidebar.SelectedItem = PrivateItem;
        _app.ShowHiddenPrivateWindows();
        ShowPrivateNode();
    }

    // The menu is for a row under the mouse, and only a public one (a private row is already private).
    private void List_ContextMenuOpening(object sender, ContextMenuEventArgs e)
    {
        var onRow = e.OriginalSource is DependencyObject d && ItemsControl.ContainerFromElement(List, d) is ListViewItem;
        if (!onRow || Model.Selected is not { Record: { IsPrivate: false } r })
        {
            e.Handled = true;
            return;
        }
        MarkPrivateItem.IsEnabled = r.Status is DownloadStatus.Finished or DownloadStatus.Paused or DownloadStatus.Queued
            or DownloadStatus.Failed or DownloadStatus.Expired;
    }

    private async void MarkPrivate_Click(object sender, RoutedEventArgs e)
    {
        if (Model.Selected is not { Record: { IsPrivate: false } r } || !_app.EnsurePrivateSetup(this, ask: false)) return;
        try { await _app.Manager.MarkPrivateAsync(r.Id, _app.PrivateConfig!.Folder); }
        catch (InvalidOperationException)
        {
            GoatDialog.Problem(this, "Pause it first", "A download that's running can't be marked private. Pause it, then try again.");
        }
        catch (PrivateFolderMissingException)
        {
            GoatDialog.Problem(this, "The private folder can't be reached", "Nothing was changed. Plug in its drive, then try again.");
        }
        catch (Exception)
        {
            // Generic on purpose: the details would name the file and the private folder.
            GoatDialog.Problem(this, "Couldn't mark it private", "Its files couldn't be moved to the private folder. Close any program using them and try again.");
        }
    }

    private void Add_Click(object sender, RoutedEventArgs e) => _app.ShowAddUrl();
    private void Settings_Click(object sender, RoutedEventArgs e) => _app.ShowSettings(this);

    private async void Resume_Click(object sender, RoutedEventArgs e)
    {
        if (Model.Selected is { } row) await _app.Manager.ResumeAsync(row.Id);
    }

    private async void Pause_Click(object sender, RoutedEventArgs e)
    {
        if (Model.Selected is { } row) await _app.Manager.PauseAsync(row.Id);
    }

    private async void Delete_Click(object sender, RoutedEventArgs e) => await DeleteSelectedAsync();

    private async Task DeleteSelectedAsync()
    {
        if (Model.Selected is not { } row) return;
        var priv = row.Record.IsPrivate;
        var answer = GoatDialog.Ask(this, "Remove this download?",
            "It comes off the list. The file stays on your disk unless you delete it too.",
            priv ? "A private download" : row.Record.FileName,
            new Choice("Cancel", IsCancel: true),
            new Choice("Delete the file too", ChoiceLook.Danger),
            new Choice("Remove from list", ChoiceLook.Primary, IsDefault: true));
        // The lock may have hidden the row while the box was open: then it stays.
        if (answer is not (1 or 2) || Model.Selected != row || !Model.IsVisible(row)) return;
        var left = await _app.Manager.DeleteAsync(row.Id, deleteFiles: answer == 1);
        if (left.Count > 0)
            GoatDialog.Problem(this, "Some files are still there",
                priv
                    ? "The download is off the list, but another program has some of its files open. Close it and delete them yourself."
                    : "The download is off the list, but another program has these open. Close it and delete them yourself.",
                priv ? null : string.Join(Environment.NewLine, left));
    }

    private async void Open_Click(object sender, RoutedEventArgs e) => await OpenSelectedAsync();

    private void OpenFolder_Click(object sender, RoutedEventArgs e)
    {
        if (Model.Selected is not { Record: var r }) return;
        try { OpenFolder(r); }
        catch (Exception ex) { GoatDialog.Problem(this, "Couldn't open it", "Windows has no program for it, or it is in use.", ex.Message); }
    }

    public static void OpenFolder(DownloadRecord r)
    {
        // A private file's folder opens plainly: explorer /select can land the file in Recent and jump lists.
        if (!r.IsPrivate && File.Exists(r.FullPath))
            Process.Start("explorer.exe", $"/select,\"{r.FullPath}\"");
        else if (Directory.Exists(r.Dir))
            ShellOpen.Open(r.Dir);
    }

    private void Open(string path)
    {
        try { ShellOpen.Open(path); }
        catch (Exception ex) { GoatDialog.Problem(this, "Couldn't open it", "Windows has no program for it, or it is in use.", ex.Message); }
    }

    private async Task OpenSelectedAsync()
    {
        var r = Model.Selected?.Record;
        if (r is { Status: DownloadStatus.PickingFiles })
        {
            // The picker was closed without a choice: open it again.
            try { await _app.Manager.ReopenPickerAsync(r.Id); }
            catch (Exception ex) { GoatDialog.Problem(this, "Couldn't open the file list", "The download engine didn't answer. Try again in a moment.", ex.Message); }
        }
        else if (r is { Status: DownloadStatus.Finished } && File.Exists(r.FullPath))
            Open(r.FullPath);
    }

    private async void List_MouseDoubleClick(object sender, MouseButtonEventArgs e) => await OpenSelectedAsync();

    private async void List_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Delete) await DeleteSelectedAsync();
        else if (e.Key == Key.Enter) await OpenSelectedAsync();
    }
}

public sealed class RelayCommand(Action run) : ICommand
{
    public event EventHandler? CanExecuteChanged { add { } remove { } }
    public bool CanExecute(object? parameter) => true;
    public void Execute(object? parameter) => run();
}
