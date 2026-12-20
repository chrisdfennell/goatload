using Goatload.Core.Grab;
using Goatload.Core.Store;
using Goatload.Core.Tests.Fakes;

namespace Goatload.Core.Tests;

public sealed class GrabTests
{
    private static string Fixture(string name) => File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Fixtures", "grab", name));

    // ---- archive.org

    [Theory]
    [InlineData("https://archive.org/download/old-film-reels-1925", "old-film-reels-1925", "")]
    [InlineData("https://archive.org/download/old-film-reels-1925/", "old-film-reels-1925", "")]
    [InlineData("https://archive.org/details/old-film-reels-1925", "old-film-reels-1925", "")]
    [InlineData("https://www.archive.org/details/old-film-reels-1925/Reel+1.mp4", "old-film-reels-1925", "")]
    [InlineData("https://archive.org/download/old-film-reels-1925/stills/", "old-film-reels-1925", "stills/")]
    public void Archive_item_links_are_recognized(string url, string id, string prefix)
    {
        Assert.Equal(new ArchiveItem(id, prefix), ArchiveOrg.Item(new Uri(url)));
    }

    [Theory]
    [InlineData("https://archive.org/download/old-film-reels-1925/Reel%201.mp4")] // one file: a plain download
    [InlineData("https://archive.org/search?query=films")]
    [InlineData("https://archive.org/")]
    [InlineData("https://notarchive.org/download/x")]
    public void Other_links_are_not_archive_items(string url) => Assert.Null(ArchiveOrg.Item(new Uri(url)));

    [Fact]
    public void Archive_metadata_gives_exact_names_sizes_and_subfolders()
    {
        var page = ArchiveOrg.Parse("old-film-reels-1925", "", Fixture("archive-metadata.json"), 5000);
        Assert.Equal("old-film-reels-1925", page.Folder);
        Assert.Equal("Old Film Reels (1925)", page.Title);
        Assert.False(page.Capped);

        var shown = page.Files.Where(f => !f.Extra).ToList();
        Assert.Equal(["notes.txt", "Reel 1.mp4", "Reel 2.mp4", "stills/Café scene.jpg", "stills/Title card #1.png"], shown.Select(f => f.Path));
        Assert.Equal(104857600, shown.Single(f => f.Path == "Reel 1.mp4").Size);
        Assert.Equal(1024, shown.Single(f => f.Path == "stills/Title card #1.png").Size);
        Assert.Null(shown.Single(f => f.Path == "notes.txt").Size);
        Assert.Equal("mp4", shown.Single(f => f.Path == "Reel 1.mp4").Type);
        Assert.All(shown, f => Assert.False(f.Junk));
    }

    [Fact]
    public void Archive_extras_are_marked_and_kept_for_the_toggle()
    {
        var page = ArchiveOrg.Parse("old-film-reels-1925", "", Fixture("archive-metadata.json"), 5000);
        var extras = page.Files.Where(f => f.Extra).Select(f => f.Path).Order(StringComparer.Ordinal).ToList();
        Assert.Equal(
        [
            "__ia_thumb.jpg", "history.sqlite", "old-film-reels-1925.thumbs/Reel 1_000001.jpg", "old-film-reels-1925_archive.torrent",
            "old-film-reels-1925_files.xml", "old-film-reels-1925_meta.sqlite", "old-film-reels-1925_meta.xml", "old-film-reels-1925_reviews.xml",
            "stills/Café scene_thumb.jpg",
        ], extras);
        // Numbers count every file, extras too, so a number means the same file whatever is shown.
        Assert.Equal(Enumerable.Range(1, page.Files.Count), page.Files.Select(f => f.Index));
    }

    [Fact]
    public void Archive_file_urls_are_encoded_per_segment()
    {
        var page = ArchiveOrg.Parse("old-film-reels-1925", "", Fixture("archive-metadata.json"), 5000);
        Assert.Equal("https://archive.org/download/old-film-reels-1925/Reel%201.mp4", page.Files.Single(f => f.Path == "Reel 1.mp4").Url);
        Assert.Equal("https://archive.org/download/old-film-reels-1925/stills/Caf%C3%A9%20scene.jpg",
            page.Files.Single(f => f.Path == "stills/Café scene.jpg").Url);
        Assert.Equal("https://archive.org/download/old-film-reels-1925/stills/Title%20card%20%231.png",
            page.Files.Single(f => f.Path == "stills/Title card #1.png").Url);
    }

    [Fact]
    public void Archive_subfolder_link_lists_only_that_folder()
    {
        var page = ArchiveOrg.Parse("old-film-reels-1925", "stills/", Fixture("archive-metadata.json"), 5000);
        Assert.Equal(["Café scene.jpg", "Title card #1.png"], page.Files.Where(f => !f.Extra).Select(f => f.Path));
        Assert.EndsWith("/stills/Caf%C3%A9%20scene.jpg", page.Files[0].Url);
    }

    [Fact]
    public void Archive_list_is_capped_and_says_so()
    {
        var page = ArchiveOrg.Parse("old-film-reels-1925", "", Fixture("archive-metadata.json"), 3);
        Assert.Equal(3, page.Files.Count);
        Assert.True(page.Capped);
    }

    [Fact]
    public void Missing_archive_item_is_a_plain_error()
    {
        var e = Assert.Throws<GrabException>(() => ArchiveOrg.Parse("nope", "", "{}", 5000));
        Assert.Contains("archive.org", e.Message);
    }

    // ---- directory listings and pages

    [Fact]
    public void Apache_index_lists_files_and_subfolders_without_sort_or_parent_links()
    {
        var html = Fixture("apache-index.html");
        Assert.True(PageLinks.IsListing(html));
        var page = new Uri("https://files.example.org/pub/images/");
        var found = PageLinks.Parse(page, page, html, listing: true);
        Assert.Equal(["earth rise.jpg", "all-images.zip", "all-images.zip.sha256", "readme.html"], found.Files.Select(f => f.Path));
        Assert.Equal("https://files.example.org/pub/images/earth%20rise.jpg", found.Files[0].Url);
        Assert.Equal(["https://files.example.org/pub/images/moon/"], found.Dirs.Select(d => d.AbsoluteUri));
    }

    [Fact]
    public void Nginx_index_decodes_names_and_drops_duplicates()
    {
        var html = Fixture("nginx-index.html");
        Assert.True(PageLinks.IsListing(html));
        var root = new Uri("https://mirror.example.org/data/");
        var sub = new Uri("https://mirror.example.org/data/logs/");
        var found = PageLinks.Parse(sub, root, html, listing: true);
        // In a subfolder the paths keep that folder, relative to where the grab started.
        Assert.Equal(["logs/Report 2026.pdf", "logs/mañana.csv"], found.Files.Select(f => f.Path));
        Assert.Equal("https://mirror.example.org/data/logs/ma%C3%B1ana.csv", found.Files[1].Url);
        Assert.Equal(["https://mirror.example.org/data/logs/logs/"], found.Dirs.Select(d => d.AbsoluteUri));
    }

    [Fact]
    public void Ordinary_page_keeps_only_file_links_resolved_against_the_page()
    {
        var html = Fixture("page.html");
        Assert.False(PageLinks.IsListing(html));
        Assert.Equal("Mission photos & papers", PageLinks.Title(html));
        var page = new Uri("https://www.example.org/missions/apollo/index.html");
        var found = PageLinks.Parse(page, page, html, listing: false);
        Assert.Equal(
        [
            "https://www.example.org/missions/apollo/files/launch.zip",
            "https://www.example.org/missions/papers/Flight%20Plan.pdf",
            "https://www.example.org/missions/apollo/photos/crew.JPG",
            "https://cdn.example.net/big/launch.zip",
            "https://www.example.org/missions/apollo/files/launch.zip.md5",
        ], found.Files.Select(f => f.Url));
        Assert.Equal(["launch.zip", "Flight Plan.pdf", "crew.JPG", "launch.zip", "launch.zip.md5"], found.Files.Select(f => f.Path));
        Assert.Empty(found.Dirs);
    }

    [Fact]
    public void Checksums_and_signatures_are_junk()
    {
        Assert.True(new GrabFile(1, "u", "a.zip.sha256", null).Junk);
        Assert.True(new GrabFile(1, "u", "a.zip.md5", null).Junk);
        Assert.True(new GrabFile(1, "u", "a.zip.asc", null).Junk);
        Assert.False(new GrabFile(1, "u", "a.zip", null).Junk);
    }

    // ---- picking and folders

    private static readonly GrabFile[] Files =
    [
        new(1, "u1", "a.zip", 10),
        new(2, "u2", "b.mp4", 20),
        new(3, "u3", "a.zip.md5", 1),
        new(4, "u4", "x_meta.xml", 1, Extra: true),
        new(5, "u5", "sub/c.MKV", 30),
    ];

    [Fact]
    public void Default_pick_leaves_out_extras_and_junk()
    {
        Assert.Equal([1, 2, 5], Grabber.Pick(Files, [], [], extras: false).Select(f => f.Index));
        Assert.Equal([1, 2, 3, 4, 5], Grabber.Pick(Files, [], [], extras: true).Select(f => f.Index));
    }

    [Theory]
    [InlineData(".zip", new[] { 1 })]
    [InlineData("ZIP", new[] { 1 })]
    [InlineData("video", new[] { 2, 5 })]
    [InlineData(".md5", new[] { 3 })]
    public void Only_takes_extensions_or_categories(string only, int[] expected)
    {
        Assert.Equal(expected, Grabber.Pick(Files, [only], [], extras: false).Select(f => f.Index));
    }

    [Fact]
    public void Numbers_pick_exactly_those_files_but_extras_still_need_the_flag()
    {
        Assert.Equal([2, 3], Grabber.Pick(Files, [], [2, 3, 4], extras: false).Select(f => f.Index));
        Assert.Equal([2, 3, 4], Grabber.Pick(Files, [], [2, 3, 4], extras: true).Select(f => f.Index));
    }

    [Fact]
    public void Target_keeps_subfolders_and_makes_every_part_safe()
    {
        var root = Path.Combine("C:\\", "dl", "item");
        Assert.Equal((Path.Combine(root, "stills"), "Café scene.jpg"), Grabber.Target(root, new GrabFile(1, "u", "stills/Café scene.jpg", null)));
        Assert.Equal((root, "a_b.zip"), Grabber.Target(root, new GrabFile(1, "u", "a:b.zip", null)));
        // Never above the folder: ".." is not a way out.
        var (dir, _) = Grabber.Target(root, new GrabFile(1, "u", "../../evil/x.zip", null));
        Assert.StartsWith(root + Path.DirectorySeparatorChar, dir + Path.DirectorySeparatorChar);
    }

    // ---- fetching

    [Fact]
    public async Task Scan_uses_the_archive_metadata_api()
    {
        var web = new FakeWeb().Serve("https://archive.org/metadata/old-film-reels-1925", "application/json", Fixture("archive-metadata.json"));
        var page = await Grabber.ScanAsync(new HttpClient(web), new Uri("https://archive.org/details/old-film-reels-1925"), null, false, default);
        Assert.Equal(14, page.Files.Count);
        Assert.Single(web.Requests);
    }

    [Fact]
    public async Task Scan_goes_into_subfolders_only_when_asked()
    {
        var web = new FakeWeb()
            .Serve("https://files.example.org/pub/images/", "text/html", Fixture("apache-index.html"))
            .Serve("https://files.example.org/pub/images/moon/", "text/html",
                "<title>Index of /pub/images/moon</title><a href=\"/pub/images/\">Parent Directory</a><a href=\"crater.png\">crater.png</a>");
        var url = new Uri("https://files.example.org/pub/images/");

        var flat = await Grabber.ScanAsync(new HttpClient(web), url, null, false, default);
        Assert.Equal("images", flat.Folder);
        Assert.DoesNotContain(flat.Files, f => f.Path.StartsWith("moon/"));

        var deep = await Grabber.ScanAsync(new HttpClient(web), url, null, true, default);
        Assert.Contains(deep.Files, f => f.Path == "moon/crater.png" && f.Url == "https://files.example.org/pub/images/moon/crater.png");
        Assert.Contains(deep.Files, f => f.Path == "all-images.zip.sha256" && f.Junk);
    }

    [Fact]
    public async Task Scan_sends_the_sites_headers()
    {
        var web = new FakeWeb().Serve("https://files.example.org/pub/images/", "text/html", Fixture("apache-index.html"));
        await Grabber.ScanAsync(new HttpClient(web), new Uri("https://files.example.org/pub/images/"),
            new RequestHeaders("session=1", "https://files.example.org/", "TestAgent/1"), false, default);
        var req = web.Requests.Single();
        Assert.Equal("session=1", req.Headers.GetValues("Cookie").Single());
        Assert.Equal("TestAgent/1", req.Headers.UserAgent.ToString());
    }

    [Fact]
    public async Task A_page_with_no_file_links_says_so()
    {
        var web = new FakeWeb().Serve("https://www.example.org/", "text/html", "<title>Hi</title><a href=\"/about\">About</a>");
        var e = await Assert.ThrowsAsync<GrabException>(() => Grabber.ScanAsync(new HttpClient(web), new Uri("https://www.example.org/"), null, false, default));
        Assert.Contains("no links to files", e.Message);
    }

    [Fact]
    public async Task A_file_or_a_missing_page_is_a_plain_error()
    {
        var web = new FakeWeb().Serve("https://www.example.org/a.zip", "application/zip", "PK");
        await Assert.ThrowsAsync<GrabException>(() => Grabber.ScanAsync(new HttpClient(web), new Uri("https://www.example.org/a.zip"), null, false, default));
        await Assert.ThrowsAsync<GrabException>(() => Grabber.ScanAsync(new HttpClient(web), new Uri("https://www.example.org/gone"), null, false, default));
    }

    [Fact]
    public async Task Is_page_knows_archive_items_and_html()
    {
        var web = new FakeWeb().Serve("https://www.example.org/", "text/html", "<p>hi</p>").Serve("https://www.example.org/a.zip", "application/zip", "PK");
        var http = new HttpClient(web);
        Assert.True(await Grabber.IsPageAsync(http, new Uri("https://archive.org/download/old-film-reels-1925"), default));
        Assert.True(await Grabber.IsPageAsync(http, new Uri("https://www.example.org/"), default));
        Assert.False(await Grabber.IsPageAsync(http, new Uri("https://www.example.org/a.zip"), default));
        Assert.False(await Grabber.IsPageAsync(http, new Uri("https://www.example.org/gone"), default));
    }
}

public sealed class GrabCommandTests : IDisposable
{
    private const string Item = "https://archive.org/download/old-film-reels-1925";
    private readonly FakeHost _host = new();
    private readonly Commands.CommandRunner _run;

    public GrabCommandTests()
    {
        _run = new Commands.CommandRunner(_host, new ManualTime());
        _host.Web.Serve("https://archive.org/metadata/old-film-reels-1925", "application/json",
            File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Fixtures", "grab", "archive-metadata.json")));
    }

    public void Dispose() => _host.Dispose();

    private async Task<System.Text.Json.Nodes.JsonNode> Run(string name, object args, bool ok = true, bool mcp = false)
    {
        var msg = new System.Text.Json.Nodes.JsonObject
        {
            ["type"] = "cmd", ["name"] = name, ["args"] = System.Text.Json.JsonSerializer.SerializeToNode(args),
        };
        if (mcp) msg["surface"] = "mcp";
        var reply = System.Text.Json.Nodes.JsonNode.Parse(await _run.RunAsync(System.Text.Json.JsonSerializer.SerializeToElement(msg)))!;
        Assert.True(reply["ok"]!.GetValue<bool>() == ok, reply.ToJsonString());
        return ok ? reply["result"]! : reply;
    }

    [Fact]
    public async Task List_shows_numbered_files_without_extras()
    {
        var rows = (await Run("grab list", new { url = Item })).AsArray();
        Assert.Equal(5, rows.Count);
        Assert.Equal("Reel 1.mp4", rows[1]!["path"]!.GetValue<string>());
        Assert.Equal(104857600, rows[1]!["sizeBytes"]!.GetValue<long>());
        Assert.Equal(14, (await Run("grab list", new { url = Item, extras = true })).AsArray().Count);
    }

    [Fact]
    public async Task Grab_queues_the_picked_files_into_the_items_folder_with_its_subfolders()
    {
        var result = await Run("grab", new { url = Item, only = new[] { ".jpg", "mp4" }, later = true });
        Assert.Contains("Queued 3 files", result["message"]!.GetValue<string>());
        var recs = await _host.Manager.RecordsAsync();
        var root = Path.Combine(_host.Settings.DownloadRoot, "old-film-reels-1925");
        Assert.Equal(3, recs.Count);
        var still = recs.Single(r => r.FileName == "Café scene.jpg");
        Assert.Equal(Path.Combine(root, "stills"), still.Dir);
        Assert.Equal("https://archive.org/download/old-film-reels-1925/stills/Caf%C3%A9%20scene.jpg", still.Url);
        Assert.Equal(Item, still.PageUrl);
        Assert.All(recs, r => Assert.Equal(DownloadStatus.Paused, r.Status));
    }

    [Fact]
    public async Task Grab_with_nothing_picked_queues_nothing()
    {
        var reply = await Run("grab", new { url = Item, only = new[] { ".iso" } }, ok: false);
        Assert.Contains("Nothing", reply["error"]!.GetValue<string>());
        Assert.Empty(await _host.Manager.RecordsAsync());
    }

    [Fact]
    public async Task A_private_site_is_never_listed_over_mcp()
    {
        _host.SetUpPrivate("2468", "archive.org");
        await Run("grab list", new { url = Item }, ok: false, mcp: true);
        await Run("grab", new { url = Item }, ok: false, mcp: true);
        Assert.Empty(await _host.Manager.RecordsAsync());
    }
}
