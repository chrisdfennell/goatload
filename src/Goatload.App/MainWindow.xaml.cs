using System.ComponentModel;
using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shapes;
using System.Windows.Shell;
using Goatload.Core.Downloads;
using Goatload.Core.Private;
using Goatload.Core.Setup;
using Goatload.Core.Store;
using Goatload.Core.Ui;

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

    /// <summary>Selects just this row (the list tells the model) and brings it into view.</summary>
    public void SelectOnly(DownloadRow row)
    {
        List.SelectedItem = row;
        List.ScrollIntoView(row);
    }

    private void List_SelectionChanged(object sender, SelectionChangedEventArgs e) =>
        Model.SetSelection(List.SelectedItems.Cast<DownloadRow>());

    // The header box: everything in view, or (when that's already so) nothing.
    private void SelectAll_Click(object sender, RoutedEventArgs e)
    {
        if (Model.HeaderCheck == true) List.UnselectAll();
        else List.SelectAll();
        // The click toggled the box itself; the selection decides what it shows.
        ((CheckBox)sender).GetBindingExpression(ToggleButton.IsCheckedProperty)?.UpdateTarget();
    }

    // Space ticks or clears the focused row's box, as a click on it would; with Shift or Ctrl it keeps the list's own meaning.
    private void List_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Space && Keyboard.Modifiers == ModifierKeys.None && e.OriginalSource is ListViewItem item)
        {
            item.IsSelected = !item.IsSelected;
            e.Handled = true;
        }
    }

    // The menu is for the selected rows, opened on one of them; Mark private only where there's a public one.
    private void List_ContextMenuOpening(object sender, ContextMenuEventArgs e)
    {
        var onRow = e.OriginalSource is DependencyObject d && ItemsControl.ContainerFromElement(List, d) is ListViewItem;
        if (!onRow || Model.SelectedRows.Count == 0)
        {
            e.Handled = true;
            return;
        }
        MarkPrivateItem.Visibility = Model.SelectedRows.Any(r => !r.Record.IsPrivate) ? Visibility.Visible : Visibility.Collapsed;
    }

    private async void MarkPrivate_Click(object sender, RoutedEventArgs e)
    {
        var rows = Model.SelectedRows.Where(r => Selection.CanMarkPrivate(r.Record)).ToList();
        if (rows.Count == 0 || !_app.EnsurePrivateSetup(this, ask: false)) return;
        // shortcut: stops at the first one that fails (those before it are moved), with that one's message; per-row results if it matters.
        try
        {
            foreach (var r in rows) await _app.Manager.MarkPrivateAsync(r.Id, _app.PrivateConfig!.Folder);
        }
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

    // Each skips the selected rows it doesn't apply to (Resume skips finished ones, Pause stopped ones).
    private async void Resume_Click(object sender, RoutedEventArgs e)
    {
        foreach (var row in Model.SelectedRows.Where(r => Selection.CanResume(r.Record)).ToList()) await _app.Manager.ResumeAsync(row.Id);
    }

    private async void Pause_Click(object sender, RoutedEventArgs e)
    {
        foreach (var row in Model.SelectedRows.Where(r => Selection.CanPause(r.Record)).ToList()) await _app.Manager.PauseAsync(row.Id);
    }

    private async void Delete_Click(object sender, RoutedEventArgs e) => await DeleteSelectedAsync();

    private async Task DeleteSelectedAsync()
    {
        var rows = Model.SelectedRows.ToList();
        if (rows.Count == 0) return;
        var one = rows.Count == 1;
        var answer = GoatDialog.Ask(this, Selection.RemoveTitle(rows.Count),
            one ? "It comes off the list. The file stays on your disk unless you delete it too."
                : "They come off the list. Their files stay on your disk unless you delete them too.",
            Selection.RemoveDetail([.. rows.Select(r => r.Record)]),
            new Choice("Cancel", IsCancel: true),
            new Choice(one ? "Delete the file too" : "Delete the files too", ChoiceLook.Danger),
            new Choice("Remove from list", ChoiceLook.Primary, IsDefault: true));
        if (answer is not (1 or 2)) return;
        var left = new List<string>();
        var privateLeft = false;
        // The lock may hide rows while the box is open or while this runs: those stay.
        foreach (var row in rows.Where(Model.IsVisible))
        {
            var l = await _app.Manager.DeleteAsync(row.Id, deleteFiles: answer == 1);
            if (row.Record.IsPrivate) privateLeft |= l.Count > 0;
            else left.AddRange(l);
        }
        if (left.Count == 0 && !privateLeft) return;
        var (gone, its) = one ? ("The download is", "its") : ("The downloads are", "their");
        GoatDialog.Problem(this, "Some files are still there",
            left.Count == 0
                ? $"{gone} off the list, but another program has some of {its} files open. Close it and delete them yourself."
                : $"{gone} off the list, but another program has these open. Close it and delete them yourself.",
            left.Count == 0 ? null : string.Join(Environment.NewLine, left));
    }

    private async void Open_Click(object sender, RoutedEventArgs e) => await OpenSelectedAsync();

    // One window per folder, however many of its downloads are selected.
    private void OpenFolder_Click(object sender, RoutedEventArgs e)
    {
        foreach (var r in Model.SelectedRows.Select(r => r.Record).DistinctBy(r => r.Dir).ToList())
        {
            try { OpenFolder(r); }
            catch (Exception ex)
            {
                GoatDialog.Problem(this, "Couldn't open it", "Windows has no program for it, or it is in use.", ex.Message);
                return;
            }
        }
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
        else if (e.Key == Key.Enter) await OpenSelectedAsync(); // one row only: Selected is null while several are selected
        else if (e.Key == Key.Escape) List.UnselectAll();
    }
}

public sealed class RelayCommand(Action run) : ICommand
{
    public event EventHandler? CanExecuteChanged { add { } remove { } }
    public bool CanExecute(object? parameter) => true;
    public void Execute(object? parameter) => run();
}
