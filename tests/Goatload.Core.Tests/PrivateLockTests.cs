using Goatload.Core.Files;
using Goatload.Core.Private;
using Goatload.Core.Store;
using Goatload.Core.Tests.Fakes;

namespace Goatload.Core.Tests;

public sealed class PrivateLockTests
{
    private static readonly PinHash Pin = PinHash.Create("1234");

    private static (PrivateLock L, ManualTime T) Make(PinHash? pin = null)
    {
        var t = new ManualTime();
        return (new PrivateLock(() => pin ?? Pin, t), t);
    }

    [Fact] public void StartsLocked() => Assert.False(Make().L.IsUnlocked);

    [Fact]
    public void WrongPin_StaysLocked()
    {
        var (l, _) = Make();
        Assert.False(l.TryUnlock("9999"));
        Assert.False(l.IsUnlocked);
    }

    [Fact]
    public void NoPinSetUp_NeverUnlocks()
    {
        var l = new PrivateLock(() => null, new ManualTime());
        Assert.False(l.TryUnlock("1234"));
        Assert.False(l.IsUnlocked);
    }

    [Fact]
    public void RightPin_Unlocks()
    {
        var (l, _) = Make();
        Assert.True(l.TryUnlock("1234"));
        Assert.True(l.IsUnlocked);
    }

    [Fact]
    public void Idle5Min_Locks_AndRaisesOnce()
    {
        var (l, t) = Make();
        var raised = 0;
        l.Locked += () => raised++;
        l.TryUnlock("1234");
        t.Advance(TimeSpan.FromMinutes(5));
        Assert.False(l.IsUnlocked);
        Assert.False(l.IsUnlocked);
        l.Lock();
        Assert.Equal(1, raised);
    }

    [Fact]
    public void Lock_RaisesOnlyWhenUnlocked()
    {
        var (l, _) = Make();
        var raised = 0;
        l.Locked += () => raised++;
        l.Lock();
        l.TryUnlock("1234");
        l.Lock();
        l.Lock();
        Assert.Equal(1, raised);
    }

    [Fact]
    public void Touch_ExtendsIdle()
    {
        var (l, t) = Make();
        l.TryUnlock("1234");
        t.Advance(TimeSpan.FromMinutes(4));
        l.Touch();
        t.Advance(TimeSpan.FromMinutes(4));
        Assert.True(l.IsUnlocked);
    }

    [Fact]
    public async Task TryUnlockAsync_RightPinUnlocks_WrongStaysLocked()
    {
        var (l, _) = Make();
        Assert.False(await l.TryUnlockAsync("9999"));
        Assert.False(l.IsUnlocked);
        Assert.True(await l.TryUnlockAsync("1234"));
        Assert.True(l.IsUnlocked);
    }

    [Theory]
    [InlineData(true, "All", true, false)]
    [InlineData(true, "Private", false, false)]
    [InlineData(true, "Private", true, true)]
    [InlineData(false, "Private", true, false)]
    [InlineData(false, "All", true, true)]
    [InlineData(false, "Finished", false, false)]
    public void Visible(bool isPrivate, string view, bool unlocked, bool expected)
    {
        var r = new DownloadRecord { Url = "https://x.test/a", FileName = "a", Dir = "C:\\", IsPrivate = isPrivate, Status = DownloadStatus.Queued };
        Assert.Equal(expected, Views.Visible(r, view, unlocked));
    }
}
