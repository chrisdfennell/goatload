using Goatload.Core;

namespace Goatload.Core.Tests;

public sealed class ToolPathsTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "goatload-tp-" + Guid.NewGuid().ToString("N"));

    public void Dispose() { try { Directory.Delete(_root, true); } catch { } }

    private string Touch(params string[] parts)
    {
        var p = Path.Combine([_root, .. parts]);
        Directory.CreateDirectory(Path.GetDirectoryName(p)!);
        File.WriteAllText(p, "");
        return p;
    }

    [Fact]
    public void Find_PrefersBaseDirTools()
    {
        var exe = Touch("app", "tools", "goat-x.exe");
        Assert.Equal(exe, ToolPaths.Find("goat-x.exe", Path.Combine(_root, "app")));
    }

    [Fact]
    public void Find_FallsBackToRepoTools()
    {
        Touch("repo", "Goatload.slnx");
        var exe = Touch("repo", "tools", "aria2", "goat-x.exe");
        var baseDir = Path.Combine(_root, "repo", "src", "a", "bin");
        Directory.CreateDirectory(baseDir);
        Assert.Equal(exe, ToolPaths.Find("goat-x.exe", baseDir));
    }

    [Fact]
    public void Find_ReturnsNullWhenMissing()
    {
        Directory.CreateDirectory(_root);
        Assert.Null(ToolPaths.Find("goat-missing-" + Guid.NewGuid().ToString("N") + ".exe", _root));
    }
}
