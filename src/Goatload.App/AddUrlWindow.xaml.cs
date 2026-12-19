using System.Windows;
using Goatload.Core;
using Goatload.Core.Downloads;
using Goatload.Core.Files;
using Goatload.Core.Private;
using Goatload.Core.Ui;

namespace Goatload.App;

public partial class AddUrlWindow : Window
{
    private const string Auto = "Auto";
    private readonly App _app;
    private bool _privateTouched;

    public AddUrlWindow(App app)
    {
        _app = app;
        InitializeComponent();
        WindowLook.Attach(this);
        Mark.Data = GoatArt.Mark;
        CategoryBox.ItemsSource = new object[] { Auto }.Concat(Enum.GetValues<Category>().Cast<object>()).ToList();
        CategoryBox.SelectedIndex = 0;

        string? clip = null;
        try { if (Clipboard.ContainsText()) clip = Clipboard.GetText(); }
        catch (System.Runtime.InteropServices.COMException) { } // clipboard busy in another app
        UrlBox.Text = string.Join(Environment.NewLine, UrlText.Extract(clip).Select(u => u.OriginalString));
        Loaded += (_, _) => { UrlBox.Focus(); UrlBox.CaretIndex = UrlBox.Text.Length; };
    }

    private bool IsPrivate => PrivateBox.IsChecked == true;

    /// <summary>Until Chris flips it himself, Private follows the links: on when any is on the private list.</summary>
    private void UrlBox_TextChanged(object sender, System.Windows.Controls.TextChangedEventArgs e)
    {
        if (!_privateTouched)
            PrivateBox.IsChecked = PrivateRules.DefaultPrivate(false, _app.PrivateConfig?.Sites ?? [], [.. UrlText.Extract(UrlBox.Text)]);
    }

    private void PrivateBox_Click(object sender, RoutedEventArgs e) => _privateTouched = true;

    /// <summary>Moves the folder between "each category's own" (empty) and the private folder; a folder Chris typed stays.</summary>
    private void PrivateBox_Changed(object sender, RoutedEventArgs e)
    {
        if (IsPrivate && !_app.EnsurePrivateSetup(this)) { PrivateBox.IsChecked = false; return; }
        var privateFolder = _app.PrivateConfig?.Folder;
        ErrorText.Visibility = Visibility.Collapsed;
        if (IsPrivate && FolderBox.Text.Length == 0)
        {
            FolderBox.Text = PrivateRules.TargetDir(true, privateFolder!, "");
            if (PrivateFolderCheck.DriveMissing(FolderBox.Text)) ShowError(App.PrivateFolderUnreachable);
        }
        else if (!IsPrivate && FolderBox.Text == privateFolder) FolderBox.Text = "";
    }

    private void Browse_Click(object sender, RoutedEventArgs e)
    {
        var dlg = new Microsoft.Win32.OpenFolderDialog { InitialDirectory = _app.Settings.DownloadRoot };
        if (dlg.ShowDialog(this) == true) FolderBox.Text = dlg.FolderName;
    }

    private void Cancel_Click(object sender, RoutedEventArgs e) => Close();
    private async void Start_Click(object sender, RoutedEventArgs e) => await AddAsync(start: true);
    private async void Later_Click(object sender, RoutedEventArgs e) => await AddAsync(start: false);

    private async Task AddAsync(bool start)
    {
        var urls = UrlText.Extract(UrlBox.Text);
        if (urls.Count == 0) { ShowError("No http, https or ftp links in there."); return; }
        var folder = FolderBox.Text.Trim();
        if (folder.Length > 0 && !Path.IsPathFullyQualified(folder)) { ShowError("Pick a full folder path, or leave it empty."); return; }
        if (IsPrivate && folder.Length > 0 && PrivateFolderCheck.IsPublic(folder, KnownFolders.Downloads(), _app.Settings.DownloadRoot))
        {
            ShowError(App.PrivateFolderPublic);
            return;
        }

        IsEnabled = false;
        try
        {
            var settings = _app.Settings;
            foreach (var u in urls)
            {
                var name = FileNames.FromUrl(u);
                var category = CategoryBox.SelectedItem is Category c ? c : Categorizer.For(name);
                var dir = folder.Length > 0 ? folder : PrivateRules.TargetDir(IsPrivate, _app.PrivateConfig?.Folder ?? "", settings.FolderFor(category));
                await _app.Manager.AddAsync(new NewDownload(u.OriginalString, null, null, name, dir, category, null, IsPrivate), start);
            }
            Close();
        }
        catch (Exception ex)
        {
            IsEnabled = true;
            // A private add's error could name the file or the private folder.
            ShowError(IsPrivate ? "Couldn't add it. Check the folder and try again." : "Couldn't add: " + ex.Message);
        }
    }

    private void ShowError(string text)
    {
        ErrorText.Text = text;
        ErrorText.Visibility = Visibility.Visible;
    }
}
