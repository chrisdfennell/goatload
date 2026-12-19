using System.Text.Json;
using Goatload.Core.Files;


namespace Goatload.Core.Tests;

public sealed class SettingsStoreTests : IDisposable
{
    private readonly string _dir = Directory.CreateTempSubdirectory("goatload-set-").FullName;
    public void Dispose() { try { Directory.Delete(_dir, true); } catch { } }

    [Fact]
    public void Load_NoFile_ReturnsDefaults()
    {
        var s = new SettingsStore(_dir).Load();
        Assert.Equal(Path.Combine(KnownFolders.Downloads(), "Goatload"), s.DownloadRoot);
        foreach (var c in Enum.GetValues<Category>()) Assert.Equal(c.ToString(), s.CategoryFolders[c]);
        Assert.Equal(16, s.Connections);
        Assert.Equal(3, s.MaxConcurrent);
        Assert.Equal(0, s.SpeedLimitKBps);
        Assert.Equal(1_048_576, s.MinCatchBytes);
        Assert.Empty(s.ExcludedExts);
        Assert.True(s.ShowCatchBox);
        Assert.False(s.StartWithWindows);
        Assert.Equal("Dusk", s.Theme);
    }

    [Fact]
    public void Defaults_SeedRatio1_Port51881()
    {
        var s = new SettingsStore(_dir).Load();
        Assert.Equal(1.0, s.SeedRatio);
        Assert.Equal(51881, s.BtPort);
    }

    [Fact]
    public void SaveThenLoad_RoundTrips()
    {
        var store = new SettingsStore(_dir);
        var s = store.Load() with { Connections = 8, MaxConcurrent = 5, SpeedLimitKBps = 500, MinCatchBytes = 5, ExcludedExts = ["pdf", "txt"], ShowCatchBox = false, StartWithWindows = true, Theme = "Hayloft", DownloadRoot = @"D:\dl" };
        s.CategoryFolders[Category.Video] = @"E:\vids";
        store.Save(s);
        var back = store.Load();
        Assert.Equal(JsonSerializer.Serialize(s), JsonSerializer.Serialize(back));
        Assert.Contains("\"Video\"", File.ReadAllText(Path.Combine(_dir, "settings.json"))); // enums as strings
    }

    [Fact]
    public void Save_IsAtomic()
    {
        var store = new SettingsStore(_dir);
        store.Save(store.Load());
        store.Save(store.Load() with { Connections = 4 });
        Assert.True(File.Exists(Path.Combine(_dir, "settings.json")));
        Assert.False(File.Exists(Path.Combine(_dir, "settings.json.tmp")));
        Assert.Equal(4, store.Load().Connections);
    }

    [Fact]
    public void Load_CorruptFile_ReturnsDefaultsAndKeepsBadCopy()
    {
        File.WriteAllText(Path.Combine(_dir, "settings.json"), "{\"Connections\":");
        var s = new SettingsStore(_dir).Load();
        Assert.Equal(16, s.Connections);
        Assert.Equal("{\"Connections\":", File.ReadAllText(Path.Combine(_dir, "settings.bad.json")));
    }

    [Fact]
    public void OldSettingsFile_FirstRunDoneFalse()
    {
        File.WriteAllText(Path.Combine(_dir, "settings.json"), """{"Connections":8,"Theme":"Hayloft"}""");
        var s = new SettingsStore(_dir).Load();
        Assert.Equal(8, s.Connections);
        Assert.False(s.FirstRunDone);
    }

    [Fact]
    public void FirstRunDone_RoundTrips()
    {
        var store = new SettingsStore(_dir);
        store.Save(store.Load() with { FirstRunDone = true });
        Assert.True(store.Load().FirstRunDone);
        store.Save(store.Load() with { FirstRunDone = false });
        Assert.False(store.Load().FirstRunDone);
    }

    [Fact]
    public void FolderFor_RelativeJoinsRoot_AbsoluteKept()
    {
        var s = new Settings { DownloadRoot = @"C:\root" };
        s.CategoryFolders[Category.Video] = @"E:\vids";
        Assert.Equal(@"C:\root\Music", s.FolderFor(Category.Music));
        Assert.Equal(@"E:\vids", s.FolderFor(Category.Video));
    }
}

public sealed class TypeListTests
{
    [Fact]
    public void ParseTypeList_NormalizesAndDedupes() =>
        Assert.Equal(["pdf", "txt", "tar.gz"], Settings.ParseTypeList("PDF, .txt  ;txt .TAR.GZ,,"));

    [Fact]
    public void ParseTypeList_Empty() => Assert.Empty(Settings.ParseTypeList("  "));
}

public sealed class SettingsSanityTests : IDisposable
{
    private readonly string _dir = Directory.CreateTempSubdirectory("goatload-set2-").FullName;
    public void Dispose() { try { Directory.Delete(_dir, true); } catch { } }

    [Fact]
    public void Load_OutOfRangeOrNullValues_AreRepaired()
    {
        File.WriteAllText(Path.Combine(_dir, "settings.json"),
            """{"Connections":0,"MaxConcurrent":99,"SpeedLimitKBps":-5,"MinCatchBytes":-1,"CategoryFolders":null,"ExcludedExts":null,"DownloadRoot":"relative\\dir","Theme":null}""");
        var s = new SettingsStore(_dir).Load();
        var d = new Settings();
        Assert.Equal(1, s.Connections);
        Assert.Equal(10, s.MaxConcurrent);
        Assert.Equal(0, s.SpeedLimitKBps);
        Assert.Equal(0, s.MinCatchBytes);
        Assert.Equal(d.DownloadRoot, s.DownloadRoot);
        Assert.Equal("Dusk", s.Theme);
        Assert.Empty(s.ExcludedExts);
        Assert.Equal(Path.Combine(d.DownloadRoot, "Music"), s.FolderFor(Files.Category.Music));
    }
}
