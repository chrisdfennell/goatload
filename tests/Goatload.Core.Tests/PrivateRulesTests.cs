using Goatload.Core.Private;

namespace Goatload.Core.Tests;

public sealed class PrivateRulesTests
{
    private static readonly string[] Sites = ["example.com"];

    [Fact]
    public void DefaultPrivate_Explicit() =>
        Assert.True(PrivateRules.DefaultPrivate(true, [], new Uri("https://other.test/a.zip")));

    [Fact]
    public void DefaultPrivate_SiteMatch() =>
        Assert.True(PrivateRules.DefaultPrivate(false, Sites, new Uri("https://other.test/a.zip"), null, new Uri("https://cdn.example.com/p")));

    [Fact]
    public void DefaultPrivate_NoSites_False() =>
        Assert.False(PrivateRules.DefaultPrivate(false, [], new Uri("https://example.com/a.zip")));

    [Fact]
    public void TargetDir_Private_IsPrivateFolder()
    {
        var root = Directory.CreateTempSubdirectory("goatload-pr-").FullName;
        try
        {
            var vault = Path.Combine(root, "vault");
            var category = Path.Combine(root, "dl", "Video");
            Assert.Equal(vault, PrivateRules.TargetDir(true, vault, category));
            Assert.True(File.GetAttributes(vault).HasFlag(FileAttributes.Hidden)); // prepared first
            Assert.Equal(category, PrivateRules.TargetDir(false, vault, category));
        }
        finally { Directory.Delete(root, true); }
    }
}
