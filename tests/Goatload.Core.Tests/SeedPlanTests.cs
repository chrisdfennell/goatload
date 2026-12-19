using Goatload.Core.Torrents;

namespace Goatload.Core.Tests;

public sealed class SeedPlanTests
{
    [Fact] public void Stop_WhenFinished() => Assert.Equal("0", SeedPlan.OptionsFor(null, 0, 100)!["seed-time"]);
    [Fact] public void Fresh() => Assert.Equal("1", SeedPlan.OptionsFor(1.0, 0, 100)!["seed-ratio"]);
    [Fact] public void Partly_Paid() => Assert.Equal("0.6", SeedPlan.OptionsFor(1.0, 40, 100)!["seed-ratio"]);
    [Fact] public void Fully_Paid() => Assert.Null(SeedPlan.OptionsFor(1.0, 100, 100));
    [Fact] public void Tiny_Remainder_IsPaid() => Assert.Null(SeedPlan.OptionsFor(1.0, 99_950, 100_000));
    [Fact] public void UnknownSize_UsesTarget() => Assert.Equal("1.5", SeedPlan.OptionsFor(1.5, 10, 0)!["seed-ratio"]);
    [Fact] public void UnknownSize_ZeroTarget_IsNull() => Assert.Null(SeedPlan.OptionsFor(0, 0, 0));
}
