using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Threading;
using Goatload.Core;
using Goatload.Core.Private;

namespace Goatload.App;

/// <summary>
/// First-run setup from step 1 (download folder), or private-mode setup from step 2. Closing early saves no vault
/// but still counts as the first run being done, so it never nags again.
/// </summary>
public partial class SetupWindow : Window
{
    private readonly App _app;
    private readonly int _first;
    private int _step;
    private bool _busy;

    public SetupWindow(App app, int startStep)
    {
        _app = app;
        _first = startStep == 1 ? 1 : 2;
        InitializeComponent();
        WindowLook.Attach(this);
        Mark.Data = GoatArt.Mark;
        RootBox.Text = app.Settings.DownloadRoot;
        PrivateBox.Text = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Goatload Private");
        Rail1Group.Visibility = _first == 1 ? Visibility.Visible : Visibility.Collapsed;
        foreach (var pb in new[] { PinBox, PinAgainBox })
        {
            pb.PreviewTextInput += (_, e) => e.Handled = !AllDigits(e.Text);
            pb.PreviewKeyDown += (_, e) => { if (e.Key == Key.Space) e.Handled = true; }; // space skips PreviewTextInput
            DataObject.AddPastingHandler(pb, (_, e) =>
            {
                if (e.SourceDataObject.GetData(DataFormats.UnicodeText) is not string s || !AllDigits(s)) e.CancelCommand();
            });
        }
        GoTo(_first);
        Closing += (_, e) => e.Cancel = _busy;
        Closed += (_, _) =>
        {
            PinBox.Clear();
            PinAgainBox.Clear();
            if (!_app.Settings.FirstRunDone) _app.SaveSettings(_app.Settings with { FirstRunDone = true });
        };
    }

    private static bool AllDigits(string s) => s.Length > 0 && s.All(char.IsAsciiDigit);

    private void GoTo(int step)
    {
        _step = step;
        ErrorText.Visibility = Visibility.Collapsed;
        StackPanel[] panels = [Step1, Step2, Step3, Step4];
        TextBlock[] rail = [Rail1, Rail2, Rail3, Rail4];
        for (var i = 0; i < 4; i++)
        {
            panels[i].Visibility = i + 1 == step ? Visibility.Visible : Visibility.Collapsed;
            rail[i].SetResourceReference(TextBlock.ForegroundProperty, i + 1 == step ? "Hay" : i + 1 < step ? "Text" : "TextDim");
        }
        BackButton.Visibility = step > _first ? Visibility.Visible : Visibility.Collapsed;
        NextButton.Content = step == 4 ? "Finish" : "Next";
        Control field = step switch { 1 => RootBox, 2 => PrivateBox, 3 => PinBox, _ => SitesBox };
        Dispatcher.BeginInvoke(() => field.Focus(), DispatcherPriority.Input); // after the panel is laid out
    }

    private void Back_Click(object sender, RoutedEventArgs e) => GoTo(_step - 1);

    private async void Next_Click(object sender, RoutedEventArgs e)
    {
        if (Check(_step) is { } error) { ShowError(error); return; }
        if (_step < 4) GoTo(_step + 1);
        else await FinishAsync();
    }

    private string? Check(int step)
    {
        switch (step)
        {
            case 1:
                return Path.IsPathFullyQualified(RootBox.Text.Trim()) ? null : "Pick a full folder path, like D:\\Downloads\\Goatload.";
            case 2:
                var folder = PrivateBox.Text.Trim();
                if (!Path.IsPathFullyQualified(folder)) return "Pick a full folder path, like D:\\Goatload Private.";
                if (!PrivateFolderCheck.IsOutside(folder, KnownFolders.Downloads())) return "Pick a folder outside your Downloads folder.";
                if (!PrivateFolderCheck.IsOutside(folder, RootBox.Text.Trim())) return "Pick a folder outside Goatload's download folder.";
                return null;
            case 3:
                if (!PinHash.IsValidPin(PinBox.Password)) return "The PIN is 4 to 8 digits.";
                return PinBox.Password == PinAgainBox.Password ? null : "The two PINs don't match.";
            default:
                var bad = ParseSites().Bad;
                return bad.Count switch
                {
                    0 => null,
                    1 => $"Line {bad[0]} isn't a site. Use a domain like example.com.",
                    _ => $"Lines {string.Join(", ", bad)} aren't sites. Use a domain like example.com.",
                };
        }
    }

    /// <summary>Normalized, de-duplicated sites, and the 1-based numbers of lines that aren't sites. Blank lines are skipped.</summary>
    private (List<string> Sites, List<int> Bad) ParseSites()
    {
        var lines = SitesBox.Text.Split('\n');
        List<string> sites = [];
        List<int> bad = [];
        for (var i = 0; i < lines.Length; i++)
        {
            var line = lines[i].Trim();
            if (line.Length == 0) continue;
            if (PrivateSites.Normalize(line) is not { } site) bad.Add(i + 1);
            else if (!sites.Contains(site)) sites.Add(site);
        }
        return (sites, bad);
    }

    private async Task FinishAsync()
    {
        var sites = ParseSites().Sites;
        var folder = PrivateBox.Text.Trim();
        var root = RootBox.Text.Trim();
        _busy = true;
        IsEnabled = false;
        try
        {
            var pin = PinBox.Password;
            var hash = await Task.Run(() => PinHash.Create(pin)); // 600k PBKDF2 rounds: off the UI thread
            _app.SavePrivateConfig(new PrivateConfig(hash, folder, sites));
            if (_first == 1) _app.SaveSettings(_app.Settings with { DownloadRoot = root, FirstRunDone = true });
        }
        catch (Exception ex)
        {
            ShowError("Couldn't save the setup: " + ex.Message);
            return;
        }
        finally
        {
            _busy = false;
            IsEnabled = true;
        }
        Close();
    }

    private void BrowseRoot_Click(object sender, RoutedEventArgs e) => Browse(RootBox);
    private void BrowsePrivate_Click(object sender, RoutedEventArgs e) => Browse(PrivateBox);

    private void Browse(TextBox box)
    {
        var dlg = new Microsoft.Win32.OpenFolderDialog { InitialDirectory = Directory.Exists(box.Text.Trim()) ? box.Text.Trim() : null };
        if (dlg.ShowDialog(this) == true) box.Text = dlg.FolderName;
    }

    private void ShowError(string text)
    {
        ErrorText.Text = text;
        ErrorText.Visibility = Visibility.Visible;
    }
}
