using Goatload.Core.Files;

namespace Goatload.Core.Commands;

public enum ArgType { Text, Int, Number, Bool, List, IntList }

/// <param name="Positional">Given in order without its name on the command line; options are given as --name value.</param>
/// <param name="PrivateOnly">Only for the command line after <c>goatload private unlock</c>; never offered over MCP.</param>
/// <param name="Hint">What the value looks like in the usage line, like "path"; defaults by type.</param>
/// <param name="Commas">A list whose text may hold several values split by commas, like "1,3"; never for links, which can contain commas.</param>
public sealed record Arg(string Name, ArgType Type, string Help, bool Required = false, bool Positional = false,
    IReadOnlyList<string>? Choices = null, bool PrivateOnly = false, string? Hint = null, bool Commas = true);

[Flags]
public enum CommandFlags
{
    None = 0,
    /// <summary>Changes nothing.</summary>
    ReadOnly = 1,
    /// <summary>Deletes something for good: the command line wants --yes, MCP clients are told to ask first.</summary>
    Destructive = 2,
    /// <summary>The private section: command line only.</summary>
    Private = 4,
    /// <summary>Command line only, for another reason (see the command).</summary>
    CliOnly = 8,
    /// <summary>The command line shows what it would do (its "list" command) and does it only with --yes.</summary>
    Confirm = 16,
}

/// <summary>Which PINs the command line asks for (never as an argument: it would land in shell history).</summary>
public enum PinPrompt { None, Pin, NewPin, PinAndNewPin }

/// <param name="Name">The command line words, like "torrent start".</param>
/// <param name="Tool">The MCP tool name.</param>
public sealed record CommandDef(string Name, string Tool, string Summary, CommandFlags Flags, IReadOnlyList<Arg> Args,
    PinPrompt Pin = PinPrompt.None, IReadOnlyList<string>? Columns = null)
{
    public bool ForMcp => (Flags & (CommandFlags.Private | CommandFlags.CliOnly)) == 0;
    public bool Destructive => Flags.HasFlag(CommandFlags.Destructive);
    public bool ReadOnly => Flags.HasFlag(CommandFlags.ReadOnly);
    public IEnumerable<Arg> McpArgs => Args.Where(a => !a.PrivateOnly);
    public string Group => Name.Contains(' ') ? Name[..Name.IndexOf(' ')] : "";
}

/// <summary>
/// Everything Goatload can be told to do, in one list. The running app serves it over its pipe; the command line and
/// the MCP server are both built from it, so a command added here shows up in both.
/// </summary>
public static class Catalog
{
    public static readonly IReadOnlyList<string> Categories = [.. Enum.GetValues<Category>().Select(c => c.ToString())];
    /// <summary>The main window's views, by the names it shows.</summary>
    public static readonly IReadOnlyList<string> ViewNames = ["All", "Downloading", "Finished", "Seeding", "Failed", "Torrents", .. Categories];

    private static readonly string[] RowColumns = ["id", "name", "status", "progress", "sizeBytes", "speedBps", "eta"];

    private static Arg Id(string help = "The download's number, from goatload list.") => new("id", ArgType.Int, help, Required: true, Positional: true);
    private static Arg Ids => new("id", ArgType.IntList, "One or more download numbers, from goatload list.", Required: true, Positional: true);
    private static Arg Folder(string help) => new("folder", ArgType.Text, help, Hint: "path");
    private static Arg Later => new("later", ArgType.Bool, "Add it paused instead of starting it.");
    private static Arg Private(string help) => new("private", ArgType.Bool, help, PrivateOnly: true);

    /// <summary>What grab list and grab share, so grab without --yes can show its list.</summary>
    private static Arg[] GrabArgs =>
    [
        new("url", ArgType.Text, "The page: an archive.org item, a folder listing or any web page.", Required: true, Positional: true),
        new("only", ArgType.List, "Only these types or categories, like .zip,.pdf or video."),
        new("files", ArgType.IntList, "Only these file numbers, from grab list, like 1,3."),
        new("subfolders", ArgType.Bool, "For a folder listing: go into its subfolders too (3 deep at most)."),
        new("extras", ArgType.Bool, "Include archive.org's own files about the item, checksums and signatures."),
    ];

    public static readonly IReadOnlyList<CommandDef> All =
    [
        // Downloads: the main window's toolbar, list and details pane.
        new("add", "add_download", "Add downloads by link (http, https or ftp), like the Add dialog.", CommandFlags.None, Columns: ["id", "name", "status", "folder"], Args:
        [
            new("url", ArgType.List, "One or more links.", Required: true, Positional: true, Commas: false),
            Folder("Folder to save into; default: the category's folder."),
            new("category", ArgType.Text, "Category; default: picked from the file type.", Choices: Categories),
            new("name", ArgType.Text, "File name to save as (one link only)."),
            Later,
            Private("Add it as a private download."),
        ]),
        new("list", "list_downloads", "List downloads, newest first, like the main window.", CommandFlags.ReadOnly,
        [
            new("view", ArgType.Text, "Which ones: a status view or a category. Default All.", Choices: ViewNames),
            Private("List the private downloads instead."),
        ], Columns: RowColumns),
        new("show", "get_download", "Show one download in full, with its log.", CommandFlags.ReadOnly, [Id()]),
        new("pause", "pause_download", "Pause one or more downloads.", CommandFlags.None, [Ids]),
        new("resume", "resume_download", "Resume or retry one or more downloads.", CommandFlags.None, [Ids]),
        new("pause-all", "pause_all_downloads", "Pause every running and waiting download.", CommandFlags.None, []),
        new("remove", "remove_download", "Take one or more downloads off the list; with --delete-files their files go too.", CommandFlags.Destructive,
        [
            Ids,
            new("delete-files", ArgType.Bool, "Delete their files from the disk as well."),
        ]),
        new("open", "open_download", "Open a finished download with its program (command line only: it can run what was downloaded).",
            CommandFlags.CliOnly, [Id()]),
        new("open-folder", "open_download_folder", "Open the folder a download is in, in File Explorer.", CommandFlags.None, [Id()]),

        // Grab: every file a page links to.
        new("grab list", "list_page_files", "List the files a web page links to, numbered: an archive.org item's files, a folder listing or a page's file links.",
            CommandFlags.ReadOnly, GrabArgs, Columns: ["index", "path", "sizeBytes", "type"]),
        new("grab", "grab_page_files", "Download the files a web page links to, each as its own download, into one folder named after the page.",
            CommandFlags.Confirm, Args:
        [
            .. GrabArgs,
            Folder("Folder to save into; default: a folder named after the item or page, in Goatload's download folder."),
            Later,
        ]),

        // Video: the catch box for a video page.
        new("video add", "add_video", "Download the video on a web page as one .mp4 (yt-dlp).", CommandFlags.None,
        [
            new("url", ArgType.Text, "The page the video is on.", Required: true, Positional: true),
            new("quality", ArgType.Text, "Height like 1080, or best (default).", Hint: "height"),
            new("name", ArgType.Text, "File name; default: from the page."),
            Folder("Folder to save into; default: the Video folder."),
            Later,
            Private("Add it as a private download."),
        ]),
        new("video qualities", "list_video_qualities", "List the qualities a video page offers.", CommandFlags.ReadOnly,
        [
            new("url", ArgType.Text, "The page the video is on.", Required: true, Positional: true),
        ], Columns: ["height", "label", "approxBytes"]),

        // Torrents: the torrent flow and its file picker.
        new("torrent add", "add_torrent", "Add a magnet link or a .torrent file. It then waits for its files to be picked (torrent files, torrent start).",
            CommandFlags.None,
        [
            new("source", ArgType.Text, "A magnet: link, or the full path of a .torrent file.", Required: true, Positional: true),
            Private("Add it as a private torrent."),
        ]),
        new("torrent files", "list_torrent_files", "List the files in a torrent that is waiting for its files to be picked.", CommandFlags.ReadOnly,
            [Id("The torrent's number, from goatload list.")], Columns: ["index", "path", "sizeBytes"]),
        new("torrent start", "start_torrent", "Pick a waiting torrent's files and start it.", CommandFlags.None,
        [
            Id("The torrent's number, from goatload list."),
            new("files", ArgType.List, "File numbers from torrent files, like 1,3; default: all."),
            Folder("Folder to save into; default: the Torrents folder."),
            Later,
            Private("Make it private."),
        ]),
        new("torrent cancel", "cancel_torrent", "Drop a torrent that is waiting for its files to be picked; nothing was downloaded yet.",
            CommandFlags.None, [Id("The torrent's number, from goatload list.")]),
        new("torrent links", "get_torrent_links", "Say whether magnet links and .torrent files open in Goatload.", CommandFlags.ReadOnly, []),
        new("torrent claim-links", "claim_torrent_links", "Make Goatload the app for magnet links and .torrent files.", CommandFlags.None, []),

        // Settings: the Settings window.
        new("settings list", "list_settings", "List every setting with its value.", CommandFlags.ReadOnly, [], Columns: ["key", "value", "help"]),
        new("settings get", "get_setting", "Show one setting.", CommandFlags.ReadOnly,
        [
            new("key", ArgType.Text, "The setting, from settings list.", Required: true, Positional: true, Choices: SettingKeys.Names),
        ]),
        new("settings set", "set_setting", "Change one setting, with the same checks as the Settings window.", CommandFlags.None,
        [
            new("key", ArgType.Text, "The setting, from settings list.", Required: true, Positional: true, Choices: SettingKeys.Names),
            new("value", ArgType.Text, "The new value.", Required: true, Positional: true),
        ]),

        // Browsers: what the installer sets up for the extensions.
        new("extension status", "get_extension_status", "Say which browsers can reach Goatload through its extension.", CommandFlags.ReadOnly, [],
            Columns: ["browser", "registered"]),
        new("extension setup", "setup_extension", "Register Goatload with Chrome, Edge and Firefox again, as the installer does.", CommandFlags.None, [],
            Columns: ["browser", "registered"]),

        // The app: tray menu.
        new("app status", "get_status", "Goatload's version, total speed and how many downloads are in each view.", CommandFlags.ReadOnly, []),
        new("app open", "open_window", "Show Goatload's main window.", CommandFlags.None, []),
        new("app quit", "quit_app", "Quit Goatload (downloads carry on from where they were next time).", CommandFlags.None, []),

        // Private: the PIN-locked section. Command line only.
        new("private status", "private_status", "Say whether private mode is set up and unlocked here.", CommandFlags.Private | CommandFlags.ReadOnly, []),
        new("private unlock", "private_unlock", "Unlock private for this command line for 5 idle minutes. Asks for the PIN.", CommandFlags.Private, [],
            PinPrompt.Pin),
        new("private lock", "private_lock", "Lock private again.", CommandFlags.Private, []),
        new("private mark", "private_mark", "Make a download private: its files move to the private folder.", CommandFlags.Private, [Id()]),
        new("private sites", "private_sites", "List the private sites (downloads from them are private).", CommandFlags.Private | CommandFlags.ReadOnly, [],
            Columns: ["site"]),
        new("private sites add", "private_sites_add", "Add private sites.", CommandFlags.Private,
            [new("site", ArgType.List, "Domains like example.com.", Required: true, Positional: true)]),
        new("private sites remove", "private_sites_remove", "Remove private sites.", CommandFlags.Private,
            [new("site", ArgType.List, "Domains like example.com.", Required: true, Positional: true)]),
        new("private folder", "private_folder", "Show the private folder, or move it for new downloads.", CommandFlags.Private,
            [new("path", ArgType.Text, "The new private folder, outside Downloads and every category folder.", Positional: true, Hint: "path")]),
        new("private pin", "private_pin", "Change the PIN. Asks for the old one and the new one.", CommandFlags.Private, [], PinPrompt.PinAndNewPin),
        new("private setup", "private_setup", "Set up private mode: its folder, sites and a PIN (asked for).", CommandFlags.Private,
        [
            new("folder", ArgType.Text, "The private folder, outside Downloads and every category folder.", Required: true, Positional: true, Hint: "path"),
            new("sites", ArgType.List, "Private sites, like example.com."),
        ], PinPrompt.NewPin),
        new("private reset-pin", "private_reset_pin",
            "Forgot the PIN: every private download is taken off the list (the files stay in the private folder) and a new PIN is set.",
            CommandFlags.Private | CommandFlags.Destructive, [], PinPrompt.NewPin),
    ];

    public static CommandDef? Find(string name) => All.FirstOrDefault(c => c.Name == name);

    /// <summary>The command named by the first one, two or three words of <paramref name="argv"/> (the longest match), and how many words it took.</summary>
    public static (CommandDef? Command, int Used) Resolve(IReadOnlyList<string> argv)
    {
        for (var n = Math.Min(3, argv.Count); n > 0; n--)
            if (Find(string.Join(' ', argv.Take(n)).ToLowerInvariant()) is { } c) return (c, n);
        return (null, 0);
    }

    public static IReadOnlyList<string> Groups => [.. All.Select(c => c.Group).Where(g => g.Length > 0).Distinct()];

    public static IReadOnlyList<CommandDef> Group(string group) => [.. All.Where(c => c.Group == group)];
}
