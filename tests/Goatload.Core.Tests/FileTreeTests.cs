using Goatload.Core.Aria2;
using Goatload.Core.Torrents;

namespace Goatload.Core.Tests;

public sealed class FileTreeTests
{
    private const string Dir = @"C:\dl\Torrents";

    // aria2 reports absolute paths, sometimes with forward slashes, in torrent order.
    private static readonly Aria2File[] Files =
    [
        new(1, "C:/dl/Torrents/Thing/b.bin", 200, 0, true),
        new(2, @"C:\dl\Torrents\Thing\sub\c.bin", 30, 0, true),
        new(3, "C:/dl/Torrents/Thing/sub/d.bin", 70, 0, true),
        new(4, "C:/dl/Torrents/Thing/a.bin", 100, 0, true),
    ];

    [Fact]
    public void Build_NestsFolders_SumsSizes()
    {
        var root = FileTree.Build(Files, Dir);

        var thing = Assert.Single(root.Children);
        Assert.Equal("Thing", thing.Name);
        Assert.Null(thing.Index);
        Assert.Equal(400, thing.Size);
        Assert.Equal(400, root.Size);
        Assert.Equal(["b.bin", "sub", "a.bin"], thing.Children.Select(c => c.Name));
        var sub = thing.Children[1];
        Assert.Equal(100, sub.Size);
        Assert.Equal(["c.bin", "d.bin"], sub.Children.Select(c => c.Name));
        Assert.Equal(2, sub.Children[0].Index);
        Assert.Equal(30, sub.Children[0].Size);
        Assert.Empty(sub.Children[0].Children);
    }

    [Fact]
    public void Build_SingleFileTorrent_TrailingSlashDir()
    {
        var root = FileTree.Build([new Aria2File(1, "C:/dl/Torrents/one.iso", 5, 0, true)], Dir + @"\");

        var leaf = Assert.Single(root.Children);
        Assert.Equal("one.iso", leaf.Name);
        Assert.Equal(1, leaf.Index);
    }

    [Fact]
    public void AllCheckedByDefault()
    {
        var root = FileTree.Build(Files, Dir);

        Assert.True(root.Checked);
        Assert.All(All(root), n => Assert.True(n.Checked));
    }

    [Fact]
    public void UncheckFolder_UnchecksChildren_ParentMixed()
    {
        var root = FileTree.Build(Files, Dir);
        var thing = root.Children[0];
        var sub = thing.Children[1];

        FileTree.SetChecked(sub, false);

        Assert.All(All(sub), n => Assert.False(n.Checked));
        Assert.Null(thing.Checked);
        Assert.Null(root.Checked);
        Assert.True(thing.Children[0].Checked);

        FileTree.SetChecked(sub.Children[0], true); // one of two back on: sub is mixed too
        Assert.Null(sub.Checked);

        FileTree.SetChecked(sub.Children[1], true); // all back on: every parent checked again
        Assert.True(sub.Checked);
        Assert.True(thing.Checked);
        Assert.True(root.Checked);
    }

    [Fact]
    public void Selected_ReturnsAria2Indexes()
    {
        var root = FileTree.Build(Files, Dir);
        Assert.Equal([1, 2, 3, 4], FileTree.Selected(root));

        FileTree.SetChecked(root.Children[0].Children[0], false); // b.bin, index 1
        FileTree.SetChecked(root.Children[0].Children[1].Children[1], false); // d.bin, index 3
        Assert.Equal([2, 4], FileTree.Selected(root));

        FileTree.SetChecked(root, false);
        Assert.Empty(FileTree.Selected(root));
    }

    private static IEnumerable<TreeNode> All(TreeNode n) => n.Children.SelectMany(All).Prepend(n);
}
