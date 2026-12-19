using Goatload.Core.Private;

namespace Goatload.Core.Tests;

public sealed class PinHashTests
{
    [Theory]
    [InlineData("1234", true)]
    [InlineData("12345678", true)]
    [InlineData("123", false)]
    [InlineData("123456789", false)]
    [InlineData("12a4", false)]
    [InlineData("１２３４", false)]
    public void Valid_4to8Digits(string pin, bool ok) => Assert.Equal(ok, PinHash.IsValidPin(pin));

    [Fact]
    public void CreateVerify_RoundTrip() => Assert.True(PinHash.Create("4821").Verify("4821"));

    [Fact]
    public void WrongPin_False()
    {
        var h = PinHash.Create("4821");
        Assert.False(h.Verify("4822"));
        Assert.False(h.Verify("abc"));
    }

    [Fact]
    public void SamePin_DifferentSalt()
    {
        var a = PinHash.Create("4821");
        var b = PinHash.Create("4821");
        Assert.NotEqual(a.Salt, b.Salt);
        Assert.NotEqual(a.Hash, b.Hash);
    }

    [Fact]
    public void UsesPinnedParameters()
    {
        var h = PinHash.Create("4821");
        Assert.Equal(600000, h.Iterations);
        Assert.Equal(16, h.Salt.Length);
        Assert.Equal(32, h.Hash.Length);
    }
}
