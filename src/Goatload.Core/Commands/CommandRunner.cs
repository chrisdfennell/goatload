using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Goatload.Core.Downloads;
using Goatload.Core.Files;
using Goatload.Core.Grab;
using Goatload.Core.Ipc;
using Goatload.Core.Private;
using Goatload.Core.Setup;
using Goatload.Core.Store;
using Goatload.Core.Video;

namespace Goatload.Core.Commands;

/// <summary>
/// Runs the catalog's commands for the pipe's <c>{type:"cmd", name, args, token?, pin?, newPin?, surface?}</c> messages.
/// Private downloads exist for a request only when it carries the token of a live <c>private unlock</c>: without
/// one, a private id is "no such download", lists leave them out and totals don't count them. Run on the app's
/// UI thread (the private lock and the app's settings live there).
/// </summary>
public sealed class CommandRunner
{
    public const int MaxPinTries = 5;
    public static readonly TimeSpan Lockout = TimeSpan.FromMinutes(5);

    private sealed record Call(CommandDef Def, ParsedArgs Args, bool Unlocked, bool Mcp, JsonElement Message);

    private readonly ICommandHost _host;
    private readonly TimeProvider _time;
    private readonly PrivateLock _lock;
    private readonly Dictionary<string, Func<Call, Task<JsonNode?>>> _handlers;
    private string? _token;
    private int _fails;
    private DateTimeOffset _lockedOutUntil;

    public CommandRunner(ICommandHost host, TimeProvider time)
    {
        _host = host;
        _time = time;
        _lock = new PrivateLock(() => _host.PrivateConfig?.Pin, time);
        _handlers = new()
        {
            ["add"] = AddAsync,
            ["list"] = ListAsync,
            ["show"] = ShowAsync,
            ["pause"] = c => OnRows(c, r => _host.Manager.PauseAsync(r.Id), "Paused"),
            ["resume"] = c => OnRows(c, r => _host.Manager.ResumeAsync(r.Id), "Resumed"),
            ["pause-all"] = PauseAllAsync,
            ["remove"] = RemoveAsync,
            ["open"] = OpenAsync,
            ["open-folder"] = async c =>
            {
                var r = await FindAsync(c);
                if (!Directory.Exists(r.Dir)) throw Fail("Its folder isn't there.");
                _host.OpenFolder(r);
                return Message($"Opened the folder of {r.Id}.");
            },
            ["grab list"] = async c => new JsonArray([.. (await PickAsync(c)).Files.Select(f => (JsonNode)new JsonObject
            {
                ["index"] = f.Index,
                ["path"] = f.Path,
                ["sizeBytes"] = f.Size,
                ["type"] = f.Type,
                ["url"] = f.Url,
            })]),
            ["grab"] = GrabAsync,
            ["video add"] = AddVideoAsync,
            ["video qualities"] = QualitiesAsync,
            ["torrent add"] = AddTorrentAsync,
            ["torrent files"] = TorrentFilesAsync,
            ["torrent start"] = StartTorrentAsync,
            ["torrent cancel"] = async c =>
            {
                var r = await WaitingTorrentAsync(c);
                await _host.Manager.CancelTorrentAsync(r.Id);
                return Message($"Dropped torrent {r.Id}.");
            },
            ["torrent links"] = c => Task.FromResult<JsonNode?>(Links()),
            ["torrent claim-links"] = ClaimLinks,
            ["settings list"] = c => Task.FromResult<JsonNode?>(new JsonArray([.. SettingKeys.All.Select(k => (JsonNode)Setting(k))])),
            ["settings get"] = c => Task.FromResult<JsonNode?>(Setting(SettingKeys.Find(c.Args.Text("key")!)!)),
            ["settings set"] = SetSettingAsync,
            ["extension status"] = c => Task.FromResult<JsonNode?>(Browsers()),
            ["extension setup"] = c =>
            {
                SetupCommand.Install(_host.UserRegistry, _host.ExePath, _host.DataDir, _host.IdsJsonPath, autostart: false, handlers: false);
                return Task.FromResult<JsonNode?>(Browsers());
            },
            ["app status"] = StatusAsync,
            ["app open"] = c => { _host.ShowMain(); return Task.FromResult<JsonNode?>(Message("Goatload's window is open.")); },
            ["app quit"] = c => { _host.Quit(); return Task.FromResult<JsonNode?>(Message("Goatload is quitting.")); },
            ["private status"] = c => Task.FromResult<JsonNode?>(new JsonObject
            {
                ["setUp"] = _host.PrivateConfig != null,
                ["unlocked"] = c.Unlocked,
                ["message"] = _host.PrivateConfig == null ? "Private mode isn't set up (goatload private setup)."
                    : c.Unlocked ? "Private is unlocked here." : "Private is locked (goatload private unlock).",
            }),
            ["private unlock"] = UnlockAsync,
            ["private lock"] = c =>
            {
                _lock.Lock();
                _token = null;
                return Task.FromResult<JsonNode?>(Message("Private is locked."));
            },
            ["private mark"] = MarkPrivateAsync,
            ["private sites"] = c => Task.FromResult<JsonNode?>(new JsonArray([.. Config().Sites.Select(s => (JsonNode)new JsonObject { ["site"] = s })])),
            ["private sites add"] = c => Sites(c, add: true),
            ["private sites remove"] = c => Sites(c, add: false),
            ["private folder"] = PrivateFolder,
            ["private pin"] = ChangePinAsync,
            ["private setup"] = SetupPrivateAsync,
            ["private reset-pin"] = ResetPinAsync,
        };
    }

    /// <summary>The catalog names this runner answers (a test checks it's all of them).</summary>
    public IEnumerable<string> Handled => _handlers.Keys;

    public async Task<byte[]> RunAsync(JsonElement msg)
    {
        try
        {
            var name = Str(msg, "name") ?? "";
            var def = Catalog.Find(name) ?? throw new CommandException(CommandError.Usage, $"Goatload has no command \"{name}\".");
            var args = Args.FromJson(def, msg.TryGetProperty("args", out var a) ? a : default);
            var call = new Call(def, args, IsUnlocked(Str(msg, "token")), Str(msg, "surface") == "mcp", msg);
            if (def.Args.Any(x => x.PrivateOnly && args.Flag(x.Name)) && !call.Unlocked) throw LockedError();
            if (def.Flags.HasFlag(CommandFlags.Private) && !call.Unlocked
                && def.Name is not ("private status" or "private unlock" or "private lock" or "private setup" or "private reset-pin"))
                throw LockedError();
            var result = await _handlers[def.Name](call);
            return JsonSerializer.SerializeToUtf8Bytes(new JsonObject { ["ok"] = true, ["result"] = result });
        }
        catch (CommandException e)
        {
            return Error(e.Code, e.Message);
        }
        catch (Exception)
        {
            // Not the exception's text: it can name a private file or the private folder.
            return Error(CommandError.Failed, "Goatload couldn't do that. Try it again in a moment.");
        }
    }

    private static byte[] Error(CommandError code, string message) =>
        JsonSerializer.SerializeToUtf8Bytes(new JsonObject { ["ok"] = false, ["code"] = (int)code, ["error"] = message });

    private static string? Str(JsonElement e, string key) =>
        e.ValueKind == JsonValueKind.Object && e.TryGetProperty(key, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;

    private static CommandException Fail(string m) => new(CommandError.Failed, m);
    private static CommandException Bad(string m) => new(CommandError.Usage, m);
    private static CommandException LockedError() => new(CommandError.Locked, "Private is locked. Run: goatload private unlock");
    private static JsonObject Message(string m) => new() { ["message"] = m };

    private bool IsUnlocked(string? token)
    {
        if (token == null || _token == null || !_lock.IsUnlocked) return false;
        if (!CryptographicOperations.FixedTimeEquals(Encoding.UTF8.GetBytes(token), Encoding.UTF8.GetBytes(_token))) return false;
        _lock.Touch();
        return true;
    }

    // ---- rows

    private static string StatusName(DownloadStatus s) => s switch
    {
        DownloadStatus.GettingInfo => "getting-info",
        DownloadStatus.PickingFiles => "picking-files",
        _ => s.ToString().ToLowerInvariant(),
    };

    private static JsonObject Row(DownloadRecord r, DownloadSnapshot? live)
    {
        var speed = live?.SpeedBps ?? 0;
        var o = new JsonObject
        {
            ["id"] = r.Id,
            ["name"] = r.FileName,
            ["kind"] = r.Kind.ToString().ToLowerInvariant(),
            ["status"] = StatusName(r.Status),
            ["progress"] = r.Status == DownloadStatus.Finished ? 100.0
                : r.TotalBytes is > 0 ? Math.Round(Math.Clamp(100.0 * r.DoneBytes / r.TotalBytes.Value, 0, 100), 1) : 0.0,
            ["sizeBytes"] = r.TotalBytes,
            ["doneBytes"] = r.DoneBytes,
            ["speedBps"] = speed,
            ["eta"] = speed > 0 && r.TotalBytes is { } t ? Units.Eta(t - r.DoneBytes, speed) : "",
            ["category"] = r.Category.ToString(),
            ["folder"] = r.Dir,
            ["url"] = r.Url,
        };
        if (r.Error != null) o["error"] = r.Error;
        if (r.Kind == DownloadKind.Torrent) o["uploadedBytes"] = r.UploadedBytes;
        if (r.IsPrivate) o["private"] = true;
        o["added"] = r.CreatedAt.ToString("o", CultureInfo.InvariantCulture);
        if (r.FinishedAt is { } f) o["finished"] = f.ToString("o", CultureInfo.InvariantCulture);
        return o;
    }

    private async Task<IReadOnlyList<DownloadRecord>> VisibleAsync(Call c) =>
        [.. (await _host.Manager.RecordsAsync()).Where(r => !r.IsPrivate || c.Unlocked)];

    /// <summary>The download <c>id</c> names, if this request may see it; a private one without unlock is as missing as a deleted one.</summary>
    private async Task<DownloadRecord> FindAsync(Call c)
    {
        var id = c.Args.Int("id")!.Value;
        return (await VisibleAsync(c)).FirstOrDefault(r => r.Id == id) ?? throw new CommandException(CommandError.NotFound, $"There's no download {id}.");
    }

    /// <summary>Every download the <c>id</c> list names, or NotFound for the first one this request can't see (before anything is done).</summary>
    private async Task<IReadOnlyList<DownloadRecord>> FindAllAsync(Call c)
    {
        var visible = (await VisibleAsync(c)).ToDictionary(r => r.Id);
        return [.. c.Args.Ints("id").Distinct().Select(id => visible.GetValueOrDefault(id)
            ?? throw new CommandException(CommandError.NotFound, $"There's no download {id}."))];
    }

    /// <summary>"3", "3 and 4", "3, 4 and 7".</summary>
    private static string IdList(IReadOnlyList<DownloadRecord> rows) =>
        rows.Count == 1 ? rows[0].Id.ToString(CultureInfo.InvariantCulture)
            : string.Join(", ", rows.SkipLast(1).Select(r => r.Id)) + " and " + rows[^1].Id;

    private DownloadSnapshot? Live(long id) => _host.Manager.Current.FirstOrDefault(s => s.Record.Id == id);

    // ---- downloads

    private async Task<JsonNode?> ListAsync(Call c)
    {
        var view = c.Args.Text("view") ?? "All";
        var priv = c.Args.Flag("private");
        var rows = (await VisibleAsync(c)).Where(r => priv ? r.IsPrivate : !r.IsPrivate && Views.Matches(r, view)).OrderByDescending(r => r.Id);
        return new JsonArray([.. rows.Select(r => (JsonNode)Row(r, Live(r.Id)))]);
    }

    private async Task<JsonNode?> ShowAsync(Call c)
    {
        var r = await FindAsync(c);
        var o = Row(r, Live(r.Id));
        if (r.PageUrl != null) o["pageUrl"] = r.PageUrl;
        o["path"] = r.FullPath;
        o["log"] = new JsonArray([.. Notices.LogLinesFor(r, _host.Manager.Notes(r.Id), _host.EngineOutput, _host.Manager.GidOf(r.Id), c.Unlocked)
            .Select(l => (JsonNode)l!)]);
        return o;
    }

    private async Task<JsonNode?> OnRows(Call c, Func<DownloadRecord, Task> act, string done)
    {
        var rows = await FindAllAsync(c);
        foreach (var r in rows) await act(r);
        return Message($"{done} {IdList(rows)}.");
    }

    private async Task<JsonNode?> PauseAllAsync(Call c)
    {
        var n = 0;
        foreach (var r in (await VisibleAsync(c)).Where(r => r.Status is DownloadStatus.Queued or DownloadStatus.Downloading or DownloadStatus.Joining))
        {
            await _host.Manager.PauseAsync(r.Id);
            n++;
        }
        return Message(n == 1 ? "Paused 1 download." : $"Paused {n} downloads.");
    }

    private async Task<JsonNode?> RemoveAsync(Call c)
    {
        var rows = await FindAllAsync(c);
        var left = new List<string>();
        var anyLeft = false;
        foreach (var r in rows)
        {
            var l = await _host.Manager.DeleteAsync(r.Id, c.Args.Flag("delete-files"));
            anyLeft |= l.Count > 0;
            if (!r.IsPrivate) left.AddRange(l); // a private download's paths are never named
        }
        var ids = IdList(rows);
        var o = Message(!anyLeft ? $"Removed {ids}."
            : $"Removed {ids} from the list, but another program has some of {(rows.Count == 1 ? "its" : "their")} files open. Close it and delete them yourself.");
        if (left.Count > 0) o["filesLeft"] = new JsonArray([.. left.Select(f => (JsonNode)f!)]);
        return o;
    }

    private async Task<JsonNode?> OpenAsync(Call c)
    {
        var r = await FindAsync(c);
        if (r.Status == DownloadStatus.PickingFiles) throw Fail($"Pick its files first: goatload torrent files {r.Id}");
        if (r.Status != DownloadStatus.Finished && r.Status != DownloadStatus.Seeding) throw Fail($"{r.Id} isn't finished yet.");
        if (!File.Exists(r.FullPath) && !Directory.Exists(r.FullPath)) throw Fail("Its file isn't there any more.");
        _host.Open(r.FullPath);
        return Message($"Opened {r.Id}.");
    }

    // ---- adding

    private PrivateConfig Config() => _host.PrivateConfig ?? throw Fail("Private mode isn't set up. Run: goatload private setup <folder>");

    /// <summary>Private when asked for, or (like the Add dialog) when a link is on the private list; that needs unlock.</summary>
    private bool IsPrivate(Call c, params Uri?[] urls)
    {
        if (c.Args.Flag("private")) { Config(); return true; }
        if (!PrivateRules.DefaultPrivate(false, _host.PrivateConfig?.Sites ?? [], urls)) return false;
        if (c.Unlocked) return true;
        throw c.Mcp ? Fail("Goatload won't add that link from here.")
            : new CommandException(CommandError.Locked, "That link is on your private list. Run goatload private unlock first, then add it again.");
    }

    /// <summary>A folder given by the caller (full path, not a public one for a private download), else the default.</summary>
    private string Folder(Call c, bool isPrivate, Category category)
    {
        var folder = c.Args.Text("folder")?.Trim();
        if (string.IsNullOrEmpty(folder)) return PrivateRules.TargetDir(isPrivate, _host.PrivateConfig?.Folder ?? "", _host.Settings.FolderFor(category));
        if (!Path.IsPathFullyQualified(folder)) throw Bad("The folder needs a full path, like D:\\Downloads.");
        if (isPrivate && PrivateFolderCheck.IsPublic(folder, KnownFolders.Downloads(), _host.Settings))
            throw Bad("Private downloads go outside Downloads, Goatload's download folder and every category folder.");
        return folder;
    }

    private async Task<JsonNode?> AddAsync(Call c)
    {
        var urls = c.Args.List("url").Select(u => Messages.WebUrl(u.Trim()) ?? throw Bad($"Not an http, https or ftp link: {u}")).ToList();
        var name = c.Args.Text("name");
        if (name != null && urls.Count > 1) throw Bad("--name works with one link only.");
        var isPrivate = IsPrivate(c, [.. urls]);
        var picked = c.Args.Text("category") is { } cat ? Enum.Parse<Category>(cat) : (Category?)null;
        var files = string.IsNullOrWhiteSpace(name) ? await NamePicker.AskAllAsync(_host.Http, urls) : [FileNames.Sanitize(name)];
        var added = new JsonArray();
        foreach (var (u, file) in urls.Zip(files))
        {
            var category = picked ?? Categorizer.For(file);
            var r = await Guard(isPrivate, () => _host.Manager.AddAsync(
                new NewDownload(u.OriginalString, null, null, file, Folder(c, isPrivate, category), category, null, isPrivate), start: !c.Args.Flag("later")));
            added.Add(Row(r, null));
        }
        return added;
    }

    /// <summary>A private add's error text could name the file or the private folder.</summary>
    private static async Task<T> Guard<T>(bool isPrivate, Func<Task<T>> add)
    {
        try { return await add(); }
        catch (Exception e) when (e is not CommandException)
        {
            throw Fail(isPrivate ? "Couldn't add it. Check the folder and try again." : "Couldn't add it: " + e.Message);
        }
    }

    private static Uri PageUrl(Call c) =>
        Messages.WebUrl(c.Args.Text("url")!.Trim()) is { } u && u.Scheme != Uri.UriSchemeFtp ? u : throw Bad("The page must be an http or https link.");

    private async Task<JsonNode?> AddVideoAsync(Call c)
    {
        var page = PageUrl(c);
        var isPrivate = IsPrivate(c, page);
        int? height = c.Args.Text("quality")?.Trim().ToLowerInvariant() switch
        {
            null or "" or "best" => null,
            var q when int.TryParse(q.TrimEnd('p'), NumberStyles.Integer, CultureInfo.InvariantCulture, out var h) && h > 0 => h,
            _ => throw Bad("Quality is a height like 1080, or best."),
        };
        var req = new VideoRequest(page, null, [], [], null, isPrivate);
        var name = c.Args.Text("name") is { Length: > 0 } n ? n : DownloadManager.DefaultVideoName(req);
        var r = await Guard(isPrivate, () => _host.Manager.AddVideoAsync(req, name, Folder(c, isPrivate, Category.Video), height, !c.Args.Flag("later"), isPrivate));
        return Row(r, null);
    }

    private async Task<JsonNode?> QualitiesAsync(Call c)
    {
        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(90));
        var options = await _host.Video.ProbeAsync(new VideoRequest(PageUrl(c), null, [], [], null), cts.Token);
        return new JsonArray([.. options.Select(o => (JsonNode)new JsonObject { ["height"] = o.Height, ["label"] = o.Label, ["approxBytes"] = o.ApproxBytes })]);
    }

    // ---- grab

    private async Task<(Uri Page, bool IsPrivate, GrabPage Scan, IReadOnlyList<GrabFile> Files)> PickAsync(Call c)
    {
        var page = PageUrl(c);
        var isPrivate = IsPrivate(c, page);
        GrabPage scan;
        using (var cts = new CancellationTokenSource(TimeSpan.FromSeconds(90)))
        {
            try { scan = await Grabber.ScanAsync(_host.Http, page, null, c.Args.Flag("subfolders"), cts.Token); }
            catch (GrabException e) { throw Fail(e.Message); }
        }
        return (page, isPrivate, scan, Grabber.Pick(scan.Files, c.Args.List("only"), [.. c.Args.Ints("files")], c.Args.Flag("extras")));
    }

    private async Task<JsonNode?> GrabAsync(Call c)
    {
        var (page, isPrivate, scan, files) = await PickAsync(c);
        if (files.Count == 0) throw Fail("Nothing on that page matches. Nothing was queued; see what's there with goatload grab list.");
        var folder = c.Args.Text("folder") is { Length: > 0 } ? Folder(c, isPrivate, Category.Other)
            : Path.Combine(PrivateRules.TargetDir(isPrivate, _host.PrivateConfig?.Folder ?? "", _host.Settings.DownloadRoot), scan.Folder);
        var start = !c.Args.Flag("later");
        foreach (var f in files)
        {
            var (dir, name) = Grabber.Target(folder, f);
            await Guard(isPrivate, () => _host.Manager.AddAsync(
                new NewDownload(f.Url, null, page.OriginalString, name, dir, Categorizer.For(name), null, isPrivate), start));
        }
        var n = files.Count == 1 ? "1 file" : $"{files.Count:N0} files";
        return Message((isPrivate ? $"Queued {n}." : $"Queued {n} into {folder}.")
            + (scan.Capped ? $" The page links to more than {Grabber.MaxFiles:N0} files; only the first {Grabber.MaxFiles:N0} were looked at." : ""));
    }

    // ---- torrents

    private async Task<JsonNode?> AddTorrentAsync(Call c)
    {
        var source = c.Args.Text("source")!.Trim();
        var isPrivate = c.Args.Flag("private");
        if (isPrivate) Config();
        AddTorrentResult result;
        try
        {
            if (source.StartsWith("magnet:", StringComparison.OrdinalIgnoreCase)) result = await _host.Manager.AddMagnetAsync(source, isPrivate);
            else
            {
                if (!Path.IsPathFullyQualified(source) || !File.Exists(source)) throw Bad("Give a magnet: link or the full path of a .torrent file.");
                if (new FileInfo(source).Length > DownloadManager.MaxTorrentBytes) throw new NotATorrentException();
                result = await _host.Manager.AddTorrentFileAsync(await File.ReadAllBytesAsync(source), isPrivate);
            }
        }
        catch (NotATorrentException e) { throw Bad(e.Message + ". Nothing was added."); }
        var r = result.Record;
        if (r.IsPrivate && !c.Unlocked)
            throw c.Mcp ? Fail("Goatload won't add that torrent from here.") : LockedError();
        var o = Row(r, null);
        o["alreadyThere"] = result.AlreadyThere;
        o["message"] = result.AlreadyThere ? $"It's already in the list as {r.Id}."
            : r.Status == DownloadStatus.GettingInfo ? $"Added {r.Id}; it's getting its info. Then: goatload torrent files {r.Id}"
            : $"Added {r.Id}. Pick its files: goatload torrent files {r.Id}, then goatload torrent start {r.Id}";
        return o;
    }

    private async Task<DownloadRecord> WaitingTorrentAsync(Call c)
    {
        var r = await FindAsync(c);
        if (r.Status == DownloadStatus.GettingInfo) throw Fail($"Torrent {r.Id} is still getting its info. Try again in a moment.");
        if (r.Status != DownloadStatus.PickingFiles) throw Fail($"{r.Id} isn't a torrent waiting for its files to be picked.");
        return r;
    }

    private async Task<IReadOnlyList<Aria2.Aria2File>> FilesOf(DownloadRecord r) =>
        await _host.Manager.PickingFilesOfAsync(r.Id) ?? throw Fail($"{r.Id} isn't a torrent waiting for its files to be picked.");

    private async Task<JsonNode?> TorrentFilesAsync(Call c)
    {
        var r = await WaitingTorrentAsync(c);
        return new JsonArray([.. (await FilesOf(r)).Select(f => (JsonNode)new JsonObject
        {
            ["index"] = f.Index,
            ["path"] = Path.GetRelativePath(r.Dir, f.Path),
            ["sizeBytes"] = f.Length,
        })]);
    }

    private async Task<JsonNode?> StartTorrentAsync(Call c)
    {
        var r = await WaitingTorrentAsync(c);
        var files = await FilesOf(r);
        var known = files.Select(f => f.Index).ToHashSet();
        var picked = c.Args.List("files").Select(f => int.TryParse(f, NumberStyles.Integer, CultureInfo.InvariantCulture, out var i) && known.Contains(i)
            ? i : throw Bad($"There's no file {f} in torrent {r.Id} (see goatload torrent files {r.Id}).")).Distinct().ToList();
        if (picked.Count == 0) picked = [.. known];
        var isPrivate = r.IsPrivate || c.Args.Flag("private");
        var folder = Folder(c, isPrivate, Category.Torrents);
        await Guard(isPrivate, async () => { await _host.Manager.StartTorrentAsync(r.Id, picked, folder, !c.Args.Flag("later"), isPrivate); return true; });
        return Message(c.Args.Flag("later") ? $"Torrent {r.Id} is added, paused." : $"Torrent {r.Id} is starting.");
    }

    private JsonObject Links()
    {
        var state = Handlers.State(_host.UserRegistry, _host.ExePath);
        return new JsonObject
        {
            ["state"] = state switch { HandlerState.Ours => "goatload", HandlerState.TakenByOther => "another-app", _ => "none" },
            ["message"] = state switch
            {
                HandlerState.Ours => "Magnet links and .torrent files open in Goatload.",
                HandlerState.TakenByOther => "Another app opens them now. Pick Goatload in Windows Settings, Apps, Default apps.",
                _ => "Nothing opens them with Goatload yet (goatload torrent claim-links).",
            },
        };
    }

    private Task<JsonNode?> ClaimLinks(Call c)
    {
        Handlers.Register(_host.UserRegistry, _host.ExePath);
        _host.AssociationsChanged();
        return Task.FromResult<JsonNode?>(Links());
    }

    // ---- settings

    private JsonObject Setting(SettingKey k) => new()
    {
        ["key"] = k.Key,
        // The Settings window shows Windows' own autostart entry, not the saved wish.
        ["value"] = k.Key == "start-with-windows" ? (Autostart.IsOn(_host.UserRegistry) ? "on" : "off") : k.Get(_host.Settings),
        ["help"] = k.Help,
    };

    private async Task<JsonNode?> SetSettingAsync(Call c)
    {
        var k = SettingKeys.Find(c.Args.Text("key")!)!;
        var before = _host.Settings;
        var s = k.Set(before, c.Args.Text("value")!);
        if (_host.PrivateConfig is { } p && k.Property is nameof(Settings.DownloadRoot) or nameof(Settings.CategoryFolders)
            && PrivateFolderCheck.Problem(p.Folder, KnownFolders.Downloads(), s) != null)
            throw Bad("Keep the download and category folders apart from the private folder.");
        _host.SaveSettings(s);
        var o = Setting(k);
        if (k.Key == "start-with-windows") { Autostart.Set(_host.UserRegistry, s.StartWithWindows, _host.ExePath); o["value"] = k.Get(s); }
        if (k.Key is "connections" or "speed-limit") await _host.ApplyEngineSettingsAsync(s);
        if (k.Key == "bt-port" && s.BtPort != before.BtPort)
        {
            await _host.RestartEngineAsync();
            o["message"] = "The download engine started again with the new port; downloads carry on where they were.";
        }
        return o;
    }

    private JsonArray Browsers() =>
        new([.. NativeHostRegistration.Status(_host.UserRegistry).Select(b => (JsonNode)new JsonObject { ["browser"] = b.Browser, ["registered"] = b.Registered })]);

    // ---- app

    private async Task<JsonNode?> StatusAsync(Call c)
    {
        var visible = (await VisibleAsync(c)).Where(r => !r.IsPrivate).ToList();
        var ids = visible.Select(r => r.Id).ToHashSet();
        var views = new JsonObject();
        foreach (var v in Catalog.ViewNames) views[v] = visible.Count(r => Views.Matches(r, v));
        return new JsonObject
        {
            ["version"] = typeof(CommandRunner).Assembly.GetName().Version?.ToString(3),
            ["running"] = visible.Count(r => r.Status is DownloadStatus.Downloading or DownloadStatus.Joining or DownloadStatus.GettingInfo),
            // Private downloads' speed isn't in here: they don't exist for this answer.
            ["speedBps"] = _host.Manager.Current.Where(s => ids.Contains(s.Record.Id)).Sum(s => s.SpeedBps),
            ["views"] = views,
        };
    }

    // ---- private

    private string NewToken()
    {
        _token = Convert.ToHexString(RandomNumberGenerator.GetBytes(32));
        return _token;
    }

    private void CheckLockout()
    {
        if (_time.GetUtcNow() < _lockedOutUntil) throw Fail("Too many wrong PINs. Try again in a few minutes.");
    }

    private void WrongPin()
    {
        if (++_fails < MaxPinTries) return;
        _fails = 0;
        _lockedOutUntil = _time.GetUtcNow() + Lockout;
    }

    private string Pin(Call c, string key) => Str(c.Message, key) ?? throw Bad("The PIN is typed at the prompt, never given as an argument.");

    private async Task<JsonNode?> UnlockAsync(Call c)
    {
        CheckLockout();
        Config();
        if (!await _lock.TryUnlockAsync(Pin(c, "pin")))
        {
            WrongPin();
            throw Fail("That PIN isn't right.");
        }
        _fails = 0;
        return Unlocked("Private is unlocked here for 5 idle minutes.");
    }

    private JsonObject Unlocked(string message) => new()
    {
        ["token"] = NewToken(),
        ["idleMinutes"] = (int)PrivateLock.Idle.TotalMinutes,
        ["message"] = message,
    };

    private async Task<JsonNode?> MarkPrivateAsync(Call c)
    {
        var cfg = Config();
        var r = await FindAsync(c);
        if (r.IsPrivate) throw Fail($"{r.Id} is private already.");
        try { await _host.Manager.MarkPrivateAsync(r.Id, cfg.Folder); }
        catch (InvalidOperationException) { throw Fail("A download that's running can't be marked private. Pause it, then try again."); }
        catch (PrivateFolderMissingException) { throw Fail("The private folder can't be reached. Nothing was changed."); }
        catch (Exception) { throw Fail("Its files couldn't be moved to the private folder. Close any program using them and try again."); }
        return Message($"{r.Id} is private now.");
    }

    private Task<JsonNode?> Sites(Call c, bool add)
    {
        var cfg = Config();
        var given = c.Args.List("site");
        var bad = given.Where(s => PrivateSites.Normalize(s) == null).ToList();
        if (bad.Count > 0) throw Bad($"Not a site: {string.Join(", ", bad)}. Use a domain like example.com.");
        var norm = given.Select(s => PrivateSites.Normalize(s)!).Distinct().ToList();
        var sites = add ? [.. cfg.Sites, .. norm.Where(s => !cfg.Sites.Contains(s))] : cfg.Sites.Where(s => !norm.Contains(s)).ToList();
        _host.SavePrivateConfig(cfg with { Sites = sites });
        return Task.FromResult<JsonNode?>(new JsonArray([.. sites.Select(s => (JsonNode)new JsonObject { ["site"] = s })]));
    }

    private string CheckedFolder(string? folder)
    {
        folder = folder?.Trim();
        if (string.IsNullOrEmpty(folder) || !Path.IsPathFullyQualified(folder)) throw Bad("The private folder needs a full path, like D:\\Goatload Private.");
        return PrivateFolderCheck.Problem(folder, KnownFolders.Downloads(), _host.Settings) is { } problem ? throw Bad(problem) : folder;
    }

    private Task<JsonNode?> PrivateFolder(Call c)
    {
        var cfg = Config();
        if (c.Args.Text("path") is { } path)
        {
            cfg = cfg with { Folder = CheckedFolder(path) };
            _host.SavePrivateConfig(cfg);
        }
        return Task.FromResult<JsonNode?>(new JsonObject { ["folder"] = cfg.Folder });
    }

    private static string NewPin(Call c)
    {
        var pin = Str(c.Message, "newPin") ?? throw Bad("The new PIN is typed at the prompt, never given as an argument.");
        return PinHash.IsValidPin(pin) ? pin : throw Bad("The PIN is 4 to 8 digits.");
    }

    private async Task<JsonNode?> ChangePinAsync(Call c)
    {
        CheckLockout();
        var cfg = Config();
        var (old, pin) = (Pin(c, "pin"), NewPin(c));
        if (!await Task.Run(() => cfg.Pin.Verify(old)))
        {
            WrongPin();
            throw Fail("The old PIN isn't right.");
        }
        _host.SavePrivateConfig(cfg with { Pin = await Task.Run(() => PinHash.Create(pin)) });
        return Message("The PIN is changed.");
    }

    private async Task<JsonNode?> SetupPrivateAsync(Call c)
    {
        if (_host.PrivateConfig != null) throw Fail("Private mode is set up already. To change it: goatload private folder, private sites, private pin.");
        var folder = CheckedFolder(c.Args.Text("folder"));
        var (sites, bad) = PrivateSites.ParseLines(string.Join('\n', c.Args.List("sites")));
        if (bad.Count > 0) throw Bad("Some sites aren't sites. Use domains like example.com.");
        var pin = NewPin(c);
        _host.SavePrivateConfig(new PrivateConfig(await Task.Run(() => PinHash.Create(pin)), folder, sites));
        await _lock.TryUnlockAsync(pin);
        return Unlocked("Private mode is set up, and unlocked here for 5 idle minutes.");
    }

    private async Task<JsonNode?> ResetPinAsync(Call c)
    {
        Config();
        var pin = NewPin(c);
        await _host.Manager.ForgetPrivateAsync();
        await _host.ResetPrivatePinAsync(pin);
        await _lock.TryUnlockAsync(pin);
        return Unlocked("Every private download is off the list (the files stay in the private folder). The new PIN is set, and private is unlocked here.");
    }
}
