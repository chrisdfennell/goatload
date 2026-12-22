using System.Diagnostics;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace Goatload.Core.Tests;

/// <summary>The store pages on the installer's last page (design.md, "Store pages on the installer's last page"):
/// scripts/store-pages.ps1 turns installer/store-pages.json and extension/ids.json into ISCC defines, and
/// installer/Goatload.iss offers one checkbox per define.</summary>
public sealed class InstallerStorePagesTests : IDisposable
{
    private const string ChromeId = "dmgmkklggnbfeldbmjiaanibpmolnidm";
    private const string EdgeId = "abcdefghijklmnopabcdefghijklmnop";
    private static readonly string Root = WholeBranchReviewTests.RepoRoot();
    private static readonly (string Browser, string Exe)[] Browsers = [("Firefox", "firefox.exe"), ("Chrome", "chrome.exe"), ("Edge", "msedge.exe")];

    private readonly string _dir = Directory.CreateTempSubdirectory("goatload-stores-").FullName;

    public void Dispose()
    {
        try { Directory.Delete(_dir, true); } catch { }
    }

    private string[] Defines(string idsJson)
    {
        var ids = Path.Combine(_dir, "ids.json");
        File.WriteAllText(ids, idsJson);
        var psi = new ProcessStartInfo("pwsh") { RedirectStandardOutput = true, RedirectStandardError = true, UseShellExecute = false };
        foreach (var a in new[] { "-NoProfile", "-NonInteractive", "-File", Path.Combine(Root, "scripts", "store-pages.ps1"), "-Ids", ids })
            psi.ArgumentList.Add(a);
        using var p = Process.Start(psi)!;
        var stdout = p.StandardOutput.ReadToEndAsync();
        var stderr = p.StandardError.ReadToEnd();
        p.WaitForExit();
        Assert.True(p.ExitCode == 0, stderr);
        return stdout.Result.Split('\n', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries)
            .Where(l => l.StartsWith("/D")).ToArray();
    }

    [Fact]
    public void EdgePage_IsLeftOutUntilItsStoreIdIsSet()
    {
        Assert.Equal(
        [
            "/DFirefoxStore=https://addons.mozilla.org/en-US/firefox/addon/goatload/",
            $"/DChromeStore=https://chromewebstore.google.com/detail/goatload/{ChromeId}",
        ], Defines($$"""{ "unpacked": "x", "edgeStore": null, "chromeStore": "{{ChromeId}}", "firefox": "goatload@goatload.app" }"""));
    }

    [Fact]
    public void EdgePage_IsOfferedOnceItsStoreIdIsSet()
    {
        var d = Defines($$"""{ "edgeStore": "{{EdgeId}}", "chromeStore": "{{ChromeId}}" }""");
        Assert.Contains($"/DEdgeStore=https://microsoftedge.microsoft.com/addons/detail/goatload/{EdgeId}", d);
        Assert.Equal(3, d.Length);
    }

    [Fact]
    public void EmptyStoreId_CountsAsNotSet()
    {
        var d = Defines("""{ "edgeStore": "", "chromeStore": null }""");
        Assert.Equal(["/DFirefoxStore=https://addons.mozilla.org/en-US/firefox/addon/goatload/"], d);
    }

    [Fact]
    public void Table_HasEveryBrowserAndOnlyIdsFromIdsJson()
    {
        using var pages = JsonDocument.Parse(File.ReadAllText(Path.Combine(Root, "installer", "store-pages.json")));
        using var ids = JsonDocument.Parse(File.ReadAllText(Path.Combine(Root, "extension", "ids.json")));
        Assert.Equal(Browsers.Select(b => b.Browser), pages.RootElement.EnumerateObject().Select(p => p.Name));
        foreach (var p in pages.RootElement.EnumerateObject())
        {
            Assert.StartsWith("https://", p.Value.GetProperty("url").GetString());
            if (p.Value.TryGetProperty("id", out var id))
            {
                Assert.True(ids.RootElement.TryGetProperty(id.GetString()!, out _), p.Name);
                Assert.Contains("{id}", p.Value.GetProperty("url").GetString());
            }
        }
    }

    [Fact]
    public void Installer_OffersEachPageInItsOwnBrowser_OnlyWhenDefined_AndNeverWhenSilent()
    {
        var iss = File.ReadAllText(Path.Combine(Root, "installer", "Goatload.iss"));
        foreach (var (browser, exe) in Browsers)
        {
            var block = Regex.Match(iss, $@"#ifdef {browser}Store\r?\n(?<line>[^\r\n]+)\r?\n#endif");
            Assert.True(block.Success, browser);
            var line = block.Groups["line"].Value;
            Assert.Contains($"{{code:BrowserExe|{exe}}}", line);
            Assert.Contains($"{{#{browser}Store}}", line);
            Assert.Contains($"Description: \"Get Goatload for {browser}\"", line);
            Assert.Contains("skipifsilent", line);
            Assert.Contains($"Check: HasBrowser('{exe}')", line);
        }
    }

    [Fact]
    public void Installer_NoLongerShipsAFirefoxXpi()
    {
        var iss = File.ReadAllText(Path.Combine(Root, "installer", "Goatload.iss"));
        Assert.DoesNotContain(".xpi", iss);
        Assert.DoesNotContain("HasFirefoxXpi", iss);
        Assert.Contains("store-pages.ps1", File.ReadAllText(Path.Combine(Root, "scripts", "build-installer.ps1")));
    }
}
