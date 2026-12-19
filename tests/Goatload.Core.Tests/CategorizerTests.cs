using Goatload.Core.Files;

namespace Goatload.Core.Tests;

public sealed class CategorizerTests
{
    [Theory]
    [InlineData("setup.EXE", Category.Programs)]
    [InlineData("ubuntu.iso", Category.Programs)]
    [InlineData("a.7z", Category.Compressed)]
    [InlineData("a.tar.gz", Category.Compressed)]
    [InlineData("a.pdf", Category.Documents)]
    [InlineData("a.flac", Category.Music)]
    [InlineData("a.mkv", Category.Video)]
    [InlineData("a.torrent", Category.Torrents)]
    [InlineData("a.xyz", Category.Other)]
    [InlineData("noext", Category.Other)]
    public void For_MapsExtension(string name, Category expected) => Assert.Equal(expected, Categorizer.For(name));
}
