using System.Text;
using System.Text.Json;
using Goatload.Core.Ipc;

namespace Goatload.Core.Tests;

public sealed class TwinCatchTests
{
    private sealed class Clock : TimeProvider
    {
        public long Now;
        public override long GetTimestamp() => Now;
        public override long TimestampFrequency => 1000;
    }

    private const string Edge = "chrome-extension://edge/", Chrome = "chrome-extension://chrome/";
    private readonly Clock _clock = new();
    private readonly TwinCatch _twins;
    private int _added;

    public TwinCatchTests() => _twins = new TwinCatch(_clock);

    private Task<byte[]> Catch(string? from, string url = "https://x.test/a.zip", bool isPrivate = false, Func<Task<byte[]>>? handle = null)
    {
        using var doc = JsonDocument.Parse(JsonSerializer.Serialize(new { type = "catch", url, from, @private = isPrivate }));
        return _twins.AnswerAsync(doc.RootElement.Clone(), handle ?? (() => { _added++; return Task.FromResult(Encoding.UTF8.GetBytes($"yes {_added}")); }));
    }

    [Fact]
    public async Task Two_copies_of_the_extension_add_one_download()
    {
        var first = await Catch(Edge);
        Assert.Equal(first, await Catch(Chrome));
        Assert.Equal(1, _added);
    }

    [Fact]
    public async Task The_next_click_on_the_same_link_counts_again()
    {
        await Catch(Edge); await Catch(Chrome);
        await Catch(Chrome); await Catch(Edge);
        Assert.Equal(2, _added);
    }

    [Theory]
    [InlineData(Edge, "https://x.test/a.zip", false, 0)]     // the same copy: wanted twice
    [InlineData(null, "https://x.test/a.zip", false, 0)]     // nobody says where it comes from
    [InlineData(Chrome, "https://x.test/b.zip", false, 0)]   // another file
    [InlineData(Chrome, "https://x.test/a.zip", true, 0)]    // public and private are never the same
    [InlineData(Chrome, "https://x.test/a.zip", false, 6000)] // much later
    public async Task Anything_else_is_a_download_of_its_own(string? from, string url, bool isPrivate, long later)
    {
        await Catch(Edge); _clock.Now += later; await Catch(from, url, isPrivate);
        Assert.Equal(2, _added);
    }

    [Fact]
    public async Task What_the_first_could_not_take_the_second_does_not_claim()
    {
        var gate = new TaskCompletionSource<byte[]>();
        var first = Catch(Edge, handle: () => gate.Task); var second = Catch(Chrome);
        Assert.False(second.IsCompleted);
        gate.SetException(new IOException("disk"));
        await Assert.ThrowsAsync<IOException>(() => first);
        Assert.Contains("\"ok\":false", Encoding.UTF8.GetString(await second));
        Assert.Equal(0, _added);
    }
}
