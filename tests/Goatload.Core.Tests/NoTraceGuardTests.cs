namespace Goatload.Core.Tests;

/// <summary>Source guard: nothing may add files to Windows Recent, and only Tray.cs may raise a balloon.</summary>
public sealed class NoTraceGuardTests
{
    [Fact]
    public void NoTraceGuard()
    {
        var root = new DirectoryInfo(AppContext.BaseDirectory);
        while (root != null && !File.Exists(Path.Combine(root.FullName, "Goatload.slnx"))) root = root.Parent;
        Assert.NotNull(root);
        var files = Directory.EnumerateFiles(Path.Combine(root.FullName, "src"), "*.cs", SearchOption.AllDirectories)
            .Where(f => !f.Split(Path.DirectorySeparatorChar).Any(d => d is "bin" or "obj")).ToList();
        Assert.NotEmpty(files);
        foreach (var f in files)
        {
            var text = File.ReadAllText(f);
            Assert.False(text.Contains("SHAddToRecentDocs"), f);
            if (Path.GetFileName(f) != "Tray.cs") Assert.False(text.Contains("ShowBalloonTip"), f);
        }
    }
}
