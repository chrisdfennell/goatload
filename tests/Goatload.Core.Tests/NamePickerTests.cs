using System.Net;
using System.Text;
using Goatload.Core.Downloads;
using Goatload.Core.Files;

namespace Goatload.Core.Tests;

public sealed class NamePickerTests
{
    private static string Pick(string url, string? server = null, string? final = null, string? browser = null, string? type = null) =>
        NamePicker.Pick(new ProbeResult(server, null, final == null ? null : new Uri(final), type), new Uri(url), browser, null);

    [Fact]
    public void ServerName_BeatsEverything() =>
        Assert.Equal("Pack_1.1.zip", Pick("https://example.com/a.rar", "Pack_1.1.zip", "https://cdn.example.com/b.7z", "my pack"));

    [Fact]
    public void FinalAddress_BeatsTheFirstOneAndTheTitle() =>
        Assert.Equal("b.7z", Pick("https://example.com/a.rar", null, "https://cdn.example.com/b.7z", "my pack"));

    [Fact]
    public void FirstAddress_WhenTheFinalOneNamesNoFile() =>
        Assert.Equal("a.rar", Pick("https://example.com/a.rar", null, "https://cdn.example.com/12345", "my pack"));

    [Fact]
    public void Title_OnlyAsLastResort_WithTheTypesExtension() =>
        Assert.Equal("my pack.zip", Pick("https://example.com/12345", browser: "my pack", type: "application/zip"));

    [Fact]
    public void BrowsersRealFileName_BeatsTheAddress() =>
        Assert.Equal("real.zip", Pick("https://example.com/download.php", browser: "real.zip"));

    [Fact]
    public void ServerNameWithoutExtension_GetsTheTypes() =>
        Assert.Equal("Pack 1.1.zip", Pick("https://example.com/12345", "Pack 1.1", type: "application/x-zip-compressed"));

    [Theory]
    [InlineData("application/octet-stream", "12345")]
    [InlineData("text/html", "12345")]
    [InlineData("application/pdf; charset=binary", "12345.pdf")]
    [InlineData("image/jpeg", "12345.jpg")]
    [InlineData("application/x-msdownload", "12345.exe")] // the server itself says it is a program
    public void AddressWithoutExtension_ByType(string type, string expected) =>
        Assert.Equal(expected, Pick("https://example.com/12345", type: type));

    [Theory]
    [InlineData("my pack", "Pack_1.1.zip", "my pack.zip")] // a name typed or pasted before the server answered
    [InlineData("Pack v1.2", "Pack_1.1.tar.gz", "Pack v1.2.tar.gz")]
    [InlineData("my pack.rar", "Pack_1.1.zip", "my pack.rar")]
    [InlineData("my pack", "12345", "my pack")]
    public void TypedName_KeepsTheFilesExtension(string typed, string real, string expected) =>
        Assert.Equal(expected, NamePicker.WithExtensionOf(typed, real));

    [Theory]
    [InlineData("my pack", "Pack_1.1.zip", ".zip")]
    [InlineData("Pack v1.1", "Pack_1.1.tar.gz", ".tar.gz")]
    [InlineData("Mr. Goat", "12345", null)] // the site didn't say
    [InlineData("v1.1", "Pack_1.1", null)]
    public void TypedNameWithoutEnding_IsAsked(string typed, string real, string? ending)
    {
        var q = NamePicker.EndingQuestion(typed, real);
        Assert.NotNull(q);
        Assert.Equal(ending, q.Ending);
    }

    [Theory]
    [InlineData("my pack.zip", "Pack_1.1.zip")]
    [InlineData("my pack.rar", "Pack_1.1.zip")] // another ending is his own choice
    [InlineData("my pack.blend", "12345")]
    [InlineData("12345", "12345")] // not typed: the site's own name
    public void OtherNames_AreNotAsked(string typed, string real) => Assert.Null(NamePicker.EndingQuestion(typed, real));

    [Fact]
    public void AddIt_GivesTheWholeName() =>
        Assert.Equal("my pack.zip", NamePicker.EndingQuestion("my pack", "Pack_1.1.zip")!.WithEnding);

    [Theory]
    [InlineData("attachment; filename=\"Pack_1.1.zip\"", "Pack_1.1.zip")]
    [InlineData("attachment; filename=Pack_1.1.zip", "Pack_1.1.zip")]
    [InlineData("attachment; filename=my pack 1.zip", "my pack 1.zip")] // not quoted, against the rules, but seen
    [InlineData("attachment; filename=\"plain.zip\"; filename*=UTF-8''r%C3%A9sum%C3%A9.zip", "résumé.zip")]
    [InlineData("attachment; filename*=UTF-8''r%C3%A9sum%C3%A9.zip; filename=\"plain.zip\"", "résumé.zip")]
    [InlineData("attachment; filename*=\"UTF-8''a%20b.zip\"", "a b.zip")]
    [InlineData("attachment; filename*=broken; filename=\"plain.zip\"", "plain.zip")]
    [InlineData("attachment; filename=\"a; b \\\"c\\\".zip\"", "a; b _c_.zip")]
    [InlineData("inline; FileName=\"x.pdf\"", "x.pdf")]
    [InlineData("attachment; filename=\"C:\\\\temp\\\\x.zip\"", "x.zip")]
    [InlineData("attachment; filename=\"../../x.zip\"", "x.zip")]
    [InlineData("attachment; filename=\"CON.zip\"", "_CON.zip")]
    [InlineData("attachment; filename=\"x.zip. \"", "x.zip")]
    [InlineData("attachment; filename=\"r\u00c3\u00a9sum\u00c3\u00a9.zip\"", "résumé.zip")] // UTF-8 bytes read as Latin-1
    [InlineData("attachment; filename=\"caf\u00e9.zip\"", "café.zip")]
    [InlineData("attachment; filename*=iso-8859-1''caf%E9%20x.zip", "café x.zip")]
    [InlineData("attachment", null)]
    [InlineData("attachment; filename=\"\"", null)]
    public void Disposition_Name(string header, string? expected) =>
        Assert.Equal(expected, ContentDisposition.FileName(header));

    [Theory]
    [InlineData("a.zip", true)]
    [InlineData("a.7z", true)]
    [InlineData("a.unitypackage", true)]
    [InlineData("a.tar.gz", true)]
    [InlineData("a.part.001", true)]
    [InlineData("Pack_1.1", false)]
    [InlineData("Dr. Goat and friends", false)]
    [InlineData("12345", false)]
    [InlineData(".zip", false)]
    public void HasExtension(string name, bool expected) => Assert.Equal(expected, FileNames.HasExtension(name));

    public static TheoryData<string, string?> Heads => new()
    {
        { "504B0304", ".zip" }, { "526172211A0700", ".rar" }, { "377ABCAF271C", ".7z" }, { "255044462D312E37", ".pdf" },
        { "89504E470D0A1A0A", ".png" }, { "FFD8FFE0", ".jpg" }, { "0000001866747970" + "69736F6D", ".mp4" },
        { "0000001866747970" + "71742020", ".mov" }, { "0000001866747970" + "68656963", null }, { "1F8B08", ".gz" },
        { "4D5A9000", null }, { "D0CF11E0A1B11AE1", null }, { "7F454C46", null }, { "", null }, { "50", null },
    };

    [Theory]
    [MemberData(nameof(Heads))]
    public void FirstBytes_Extension(string hex, string? expected) =>
        Assert.Equal(expected, FileTypes.FromBytes(Convert.FromHexString(hex)));

    private sealed class Redirecting : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage q, CancellationToken ct)
        {
            var r = new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new ByteArrayContent(Encoding.ASCII.GetBytes("x")),
                RequestMessage = new HttpRequestMessage(HttpMethod.Get, "https://cdn.example.com/files/real.zip"),
            };
            return Task.FromResult(r);
        }
    }

    [Fact]
    public async Task Ask_UsesTheAddressAfterRedirects()
    {
        using var http = new HttpClient(new Redirecting());
        Assert.Equal("real.zip", await NamePicker.AskAsync(http, new Uri("https://example.com/12345"), TimeSpan.FromSeconds(5)));
    }

    [Fact]
    public async Task Ask_Ftp_FallsBackToTheAddress()
    {
        using var http = new HttpClient();
        Assert.Equal("a.zip", await NamePicker.AskAsync(http, new Uri("ftp://example.com/a.zip"), TimeSpan.FromSeconds(5)));
    }
}
