using System.Text.RegularExpressions;
using Goatload.Core.Commands;

namespace Goatload.Core.Tests;

/// <summary>
/// Every button, menu item and tray item in the app either has a command (so the command line and MCP can do it too)
/// or is listed here as window-only. A new one fails this test until it's one or the other.
/// </summary>
public sealed class UiCoverageTests
{
    private const string WindowOnly = "";

    private static readonly Dictionary<string, string> Actions = new()
    {
        ["MainWindow:Add_Click"] = "add",
        ["MainWindow:Resume_Click"] = "resume",
        ["MainWindow:Pause_Click"] = "pause",
        ["MainWindow:Delete_Click"] = "remove",
        ["MainWindow:Settings_Click"] = "settings set",
        ["MainWindow:MarkPrivate_Click"] = "private mark",
        ["MainWindow:Open_Click"] = "open",
        ["MainWindow:List_MouseDoubleClick"] = "open",
        ["MainWindow:OpenFolder_Click"] = "open-folder",
        ["MainWindow:SelectAll_Click"] = WindowOnly, // selecting rows; the commands take several ids instead
        ["AddUrlWindow:Start_Click"] = "add",
        ["AddUrlWindow:Later_Click"] = "add",
        ["AddUrlWindow:PrivateBox_Click"] = "add",
        ["AddUrlWindow:Browse_Click"] = WindowOnly, // a folder picker; the command takes --folder
        ["AddUrlWindow:Cancel_Click"] = WindowOnly,
        ["AddUrlWindow:Grab_Click"] = "grab list",
        ["GrabWindow:Start_Click"] = "grab",
        ["GrabWindow:Later_Click"] = "grab", // --later
        ["GrabWindow:Check_Click"] = "grab", // --files
        ["GrabWindow:All_Click"] = "grab",
        ["GrabWindow:Filter_Click"] = "grab", // --only, --extras
        ["GrabWindow:Subfolders_Click"] = "grab", // --subfolders
        ["GrabWindow:Browse_Click"] = WindowOnly,
        ["GrabWindow:Cancel_Click"] = WindowOnly,
        ["CatchWindow:Start_Click"] = "video add", // and add, for a file from the browser
        ["CatchWindow:Later_Click"] = "video add",
        ["CatchWindow:Browse_Click"] = WindowOnly,
        ["CatchWindow:Cancel_Click"] = WindowOnly,
        ["TorrentPickerWindow:Start_Click"] = "torrent start",
        ["TorrentPickerWindow:Later_Click"] = "torrent start",
        ["TorrentPickerWindow:Check_Click"] = "torrent start", // --files
        ["TorrentPickerWindow:Cancel_Click"] = "torrent cancel",
        ["TorrentPickerWindow:Browse_Click"] = WindowOnly,
        ["SettingsWindow:Save_Click"] = "settings set",
        ["SettingsWindow:ClaimHandlers_Click"] = "torrent claim-links",
        ["SettingsWindow:BrowseRoot_Click"] = WindowOnly,
        ["SettingsWindow:BrowsePrivate_Click"] = WindowOnly,
        ["SettingsWindow:Cancel_Click"] = WindowOnly,
        ["SetupWindow:Next_Click"] = "private setup",
        ["SetupWindow:Back_Click"] = WindowOnly,
        ["SetupWindow:BrowseRoot_Click"] = WindowOnly,
        ["SetupWindow:BrowsePrivate_Click"] = WindowOnly,
        ["PinWindow:Unlock_Click"] = "private unlock",
        ["PinWindow:Forgot_Click"] = "private reset-pin",
        ["Tray:Open"] = "app open",
        ["Tray:Add URL…"] = "add",
        ["Tray:Pause all"] = "pause-all",
        ["Tray:Quit"] = "app quit",
    };

    private static string AppDir()
    {
        for (var d = new DirectoryInfo(AppContext.BaseDirectory); d != null; d = d.Parent)
            if (File.Exists(Path.Combine(d.FullName, "Goatload.slnx"))) return Path.Combine(d.FullName, "src", "Goatload.App");
        throw new InvalidOperationException("repo root not found");
    }

    private static IEnumerable<string> FoundActions()
    {
        var dir = AppDir();
        foreach (var xaml in Directory.EnumerateFiles(dir, "*.xaml", SearchOption.AllDirectories))
            foreach (Match m in Regex.Matches(File.ReadAllText(xaml), "Click=\"(\\w+)\""))
                yield return Path.GetFileNameWithoutExtension(xaml) + ":" + m.Groups[1].Value;
        foreach (Match m in Regex.Matches(File.ReadAllText(Path.Combine(dir, "Tray.cs")), "Items\\.Add\\(\"([^\"]+)\""))
            yield return "Tray:" + m.Groups[1].Value;
    }

    [Fact]
    public void Every_ui_action_has_a_command_or_is_window_only()
    {
        var unknown = FoundActions().Distinct().Where(a => !Actions.ContainsKey(a)).ToList();
        Assert.True(unknown.Count == 0, "No command for: " + string.Join(", ", unknown) + ". Add one to the Catalog, or list it here as window-only.");
    }

    [Fact]
    public void The_list_names_real_commands_and_real_actions()
    {
        Assert.All(Actions.Values.Where(v => v != WindowOnly), name => Assert.NotNull(Catalog.Find(name)));
        var found = FoundActions().ToHashSet();
        Assert.All(Actions.Keys, k => Assert.Contains(k, found));
    }
}
