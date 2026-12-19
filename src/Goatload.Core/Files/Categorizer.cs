namespace Goatload.Core.Files;

public enum Category { Compressed, Documents, Music, Programs, Video, Torrents, Other }

public static class Categorizer
{
    private static readonly Dictionary<string, Category> ByExt = Build();

    private static Dictionary<string, Category> Build()
    {
        var d = new Dictionary<string, Category>(StringComparer.OrdinalIgnoreCase);
        void Add(Category c, string list) { foreach (var e in list.Split(' ')) d[e] = c; }
        Add(Category.Compressed, "zip rar 7z gz bz2 xz tar tgz zst cab arj lzh ace tar.gz tar.bz2 tar.xz tar.zst");
        Add(Category.Documents, "pdf doc docx xls xlsx ppt pptx odt ods odp rtf txt csv epub");
        Add(Category.Music, "mp3 wav flac aac m4a ogg opus wma aif aiff");
        Add(Category.Programs, "exe msi msix msixbundle appx iso img apk jar");
        Add(Category.Video, "mp4 mkv avi mov wmv flv webm m4v mpg mpeg ts 3gp ogv");
        Add(Category.Torrents, "torrent");
        return d;
    }

    public static Category For(string fileName)
    {
        var ext = FileNames.Extension(fileName).TrimStart('.');
        return ext.Length > 0 && ByExt.TryGetValue(ext, out var c) ? c : Category.Other;
    }
}
