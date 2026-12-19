using Goatload.Core.Downloads;

namespace Goatload.Core.Tests;

public sealed class StrandsTests
{
    [Fact] public void FromBitfield_HalfDone() => Assert.Equal([1.0, 0.0], Strands.FromBitfield("f0", 8, 2));
    [Fact] public void FromBitfield_AllDone() => Assert.Equal([1.0, 1.0, 1.0, 1.0], Strands.FromBitfield("ff", 8, 4));
    [Fact] public void FromBitfield_Null_AllZero() => Assert.Equal([0.0, 0.0, 0.0], Strands.FromBitfield(null, 8, 3));
    [Fact] public void FromBitfield_ZeroPieces_AllZero() => Assert.Equal([0.0, 0.0], Strands.FromBitfield("ff", 0, 2));
    [Fact] public void FromBitfield_MorePiecesThanBuckets() => Assert.Equal([1.0, 0.0, 0.0, 0.0], Strands.FromBitfield("c0", 8, 4));
    [Fact] public void FromBitfield_IgnoresPaddingBits() => Assert.Equal([1.0, 1.0, 1.0], Strands.FromBitfield("e0", 3, 3));
    [Fact] public void FromBitfield_PartialBucket() => Assert.Equal([0.5, 0.25], Strands.FromBitfield("c8", 8, 2));
    [Fact] public void FromBitfield_ShortOrBadHex_NoThrow() => Assert.Equal([0.5, 0.0], Strands.FromBitfield("fz", 16, 2));
    [Fact] public void FromBitfield_NoBuckets_Empty() => Assert.Empty(Strands.FromBitfield("ff", 8, 0));
}
