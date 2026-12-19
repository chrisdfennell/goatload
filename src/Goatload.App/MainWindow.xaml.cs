using System.ComponentModel;
using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Shell;
using Goatload.Core.Private;
using Goatload.Core.Setup;
using Goatload.Core.Store;

namespace Goatload.App;

public partial class MainWindow : Window
{
    private readonly App _app;
    public MainViewModel Model { get; } = new();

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
        if (Sidebar.SelectedItem is ListBoxItem { Tag: string view }) Model.SelectedView = view;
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
        var answer = GoatDialog.Ask(this, "Remove this download?",
            "It comes off the list. The file stays on your disk unless you delete it too.",
            row.Record.FileName,
            new Choice("Cancel", IsCancel: true),
            new Choice("Delete the file too", ChoiceLook.Danger),
            new Choice("Remove from list", ChoiceLook.Primary, IsDefault: true));
        if (answer is not (1 or 2)) return;
        var left = await _app.Manager.DeleteAsync(row.Id, deleteFiles: answer == 1);
        if (left.Count > 0)
            GoatDialog.Problem(this, "Some files are still there",
                "The download is off the list, but another program has these open. Close it and delete them yourself.",
                string.Join(Environment.NewLine, left));
    }

    private async void Open_Click(object sender, RoutedEventArgs e) => await OpenSelectedAsync();

    private void OpenFolder_Click(object sender, RoutedEventArgs e)
    {
        if (Model.Selected is not { Record: var r }) return;
        // A private file's folder opens plainly: explorer /select can land the file in Recent and jump lists.
        if (!r.IsPrivate && File.Exists(r.FullPath))
            Process.Start("explorer.exe", $"/select,\"{r.FullPath}\"");
        else if (Directory.Exists(r.Dir))
            Open(r.Dir);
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
