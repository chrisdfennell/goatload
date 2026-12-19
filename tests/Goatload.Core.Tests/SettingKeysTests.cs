using Goatload.Core.Commands;
using Goatload.Core.Files;

namespace Goatload.Core.Tests;

public sealed class SettingKeysTests
{
    // Not settings anyone sets: bookkeeping the app writes itself.
    private static readonly string[] Internal = [nameof(Settings.YtDlpLastUpdate), nameof(Settings.FirstRunDone)];

    [Fact]
    public void Every_setting_has_a_key()
    {
        var covered = SettingKeys.All.Select(k => k.Property).ToHashSet();
        var missing = typeof(Settings).GetProperties().Select(p => p.Name).Except(Internal).Where(p => !covered.Contains(p));
        Assert.Empty(missing);
        Assert.Equal(Enum.GetValues<Category>().Length, SettingKeys.All.Count(k => k.Property == nameof(Settings.CategoryFolders)));
    }

    [Theory]
    [InlineData("connections", "8", "8")]
    [InlineData("max-concurrent", "5", "5")]
    [InlineData("speed-limit", "500", "500")]
    [InlineData("speed-limit", "0", "0")]
    [InlineData("min-catch-mb", "2.5", "2.5")]
    [InlineData("excluded-types", ".PDF, txt txt", "pdf, txt")]
    [InlineData("catch-box", "off", "off")]
    [InlineData("start-with-windows", "yes", "on")]
    [InlineData("theme", "hayloft", "Hayloft")]
    [InlineData("seed-ratio", "2", "2.0")]
    [InlineData("seed-ratio", "off", "off")]
    [InlineData("bt-port", "6881", "6881")]
    [InlineData("download-root", @"D:\Loads", @"D:\Loads")]
    [InlineData("folder-video", "Films", "Films")]
    [InlineData("folder-video", "", "Video")]
    public void Set_then_get(string key, string value, string shown)
    {
        var k = SettingKeys.Find(key)!;
        Assert.Equal(shown, k.Get(k.Set(new Settings(), value)));
    }

    [Theory]
    [InlineData("connections", "0")]
    [InlineData("connections", "17")]
    [InlineData("max-concurrent", "11")]
    [InlineData("speed-limit", "-1")]
    [InlineData("min-catch-mb", "-1")]
    [InlineData("min-catch-mb", "lots")]
    [InlineData("catch-box", "maybe")]
    [InlineData("theme", "neon")]
    [InlineData("seed-ratio", "0.05")]
    [InlineData("seed-ratio", "101")]
    [InlineData("bt-port", "80")]
    [InlineData("download-root", "relative\\path")]
    public void Bad_values_are_refused_like_the_settings_window(string key, string value)
    {
        var e = Assert.Throws<CommandException>(() => SettingKeys.Find(key)!.Set(new Settings(), value));
        Assert.Equal(CommandError.Usage, e.Code);
    }

    [Fact]
    public void Category_folder_lands_in_the_dictionary()
    {
        var s = SettingKeys.Find("folder-music")!.Set(new Settings(), @"E:\Tunes");
        Assert.Equal(@"E:\Tunes", s.FolderFor(Category.Music));
        Assert.Equal(new Settings().FolderFor(Category.Video), s.FolderFor(Category.Video));
    }

    [Fact]
    public void Min_catch_is_stored_in_bytes()
    {
        Assert.Equal(2 * 1_048_576, SettingKeys.Find("min-catch-mb")!.Set(new Settings(), "2").MinCatchBytes);
    }
}
