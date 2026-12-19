using System.ComponentModel;
using Goatload.Core.Aria2;
using Goatload.Core.Files;

namespace Goatload.Core.Torrents;

/// <summary>One folder or file of a torrent in the picker. Checked is null when a folder is partly picked.</summary>
public sealed class TreeNode : INotifyPropertyChanged
{
    private bool? _checked = true;

    public string Name { get; init; } = "";
    public long Size { get; internal set; }
    public string SizeText => Units.Size(Size);
    /// <summary>aria2's 1-based file index; null for a folder.</summary>
    public int? Index { get; init; }
    public TreeNode? Parent { get; init; }
    public List<TreeNode> Children { get; } = [];

    public bool? Checked
    {
        get => _checked;
        set
        {
            if (_checked == value) return;
            _checked = value;
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(Checked)));
        }
    }

    public event PropertyChangedEventHandler? PropertyChanged;
}

public static class FileTree
{
    /// <summary>aria2's file list as folders and files, relative to <paramref name="downloadDir"/>, all checked.</summary>
    public static TreeNode Build(IReadOnlyList<Aria2File> files, string downloadDir)
    {
        var root = new TreeNode();
        var prefix = downloadDir.Replace('\\', '/').TrimEnd('/') + "/";
        foreach (var f in files)
        {
            var path = f.Path.Replace('\\', '/');
            if (path.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)) path = path[prefix.Length..];
            var parts = path.Split('/', StringSplitOptions.RemoveEmptyEntries);
            if (parts.Length == 0) parts = ["File " + f.Index];
            var node = root;
            node.Size += f.Length;
            foreach (var folder in parts[..^1])
            {
                var next = node.Children.FirstOrDefault(c => c.Index == null && c.Name == folder);
                if (next == null) node.Children.Add(next = new TreeNode { Name = folder, Parent = node });
                node = next;
                node.Size += f.Length;
            }
            node.Children.Add(new TreeNode { Name = parts[^1], Index = f.Index, Size = f.Length, Parent = node });
        }
        return root;
    }

    /// <summary>Checks or unchecks a node and everything under it; folders above become null when mixed.</summary>
    public static void SetChecked(TreeNode node, bool value)
    {
        Cascade(node, value);
        for (var p = node.Parent; p != null; p = p.Parent)
            p.Checked = p.Children.All(c => c.Checked == true) ? true : p.Children.All(c => c.Checked == false) ? false : null;
    }

    private static void Cascade(TreeNode node, bool value)
    {
        node.Checked = value;
        foreach (var c in node.Children) Cascade(c, value);
    }

    /// <summary>The checked files' aria2 indexes, ascending (for select-file).</summary>
    public static IReadOnlyList<int> Selected(TreeNode root) => [.. Files(root).Where(n => n.Checked == true).Select(n => n.Index!.Value).Order()];

    private static IEnumerable<TreeNode> Files(TreeNode n) => n.Index != null ? [n] : n.Children.SelectMany(Files);
}
