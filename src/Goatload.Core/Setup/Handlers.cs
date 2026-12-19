using Microsoft.Win32;

namespace Goatload.Core.Setup;

public enum HandlerState { Ours, NotRegistered, TakenByOther }

/// <summary>.torrent and magnet: handlers under HKCU\Software\Classes. UserChoice keys are Windows' own and never written.</summary>
public static class Handlers
{
    private const string Classes = @"Software\Classes\";
    private const string TorrentId = "Goatload.Torrent";
    private const string MagnetId = "Goatload.Magnet";
    private const string Caps = @"Software\Goatload\Capabilities";
    private const string Registered = @"Software\RegisteredApplications";
    private const string TorrentChoice = @"Software\Microsoft\Windows\CurrentVersion\Explorer\FileExts\.torrent\UserChoice";
    private const string MagnetChoice = @"Software\Microsoft\Windows\Shell\Associations\UrlAssociations\magnet\UserChoice";

    public static void Register(RegistryKey hkcu, string exePath)
    {
        var cmd = $"\"{exePath}\" \"%1\"";
        ProgId(hkcu, TorrentId, "Torrent file", exePath, cmd, urlProtocol: false);
        ProgId(hkcu, MagnetId, "Magnet link", exePath, cmd, urlProtocol: true);
        Set(hkcu, Classes + ".torrent", null, TorrentId);
        Set(hkcu, Classes + @".torrent\OpenWithProgids", TorrentId, "");
        Set(hkcu, Classes + "magnet", null, "URL:Magnet link");
        Set(hkcu, Classes + "magnet", "URL Protocol", "");
        Set(hkcu, Classes + @"magnet\shell\open\command", null, cmd);
        Set(hkcu, Caps, "ApplicationName", "Goatload");
        Set(hkcu, Caps + @"\FileAssociations", ".torrent", TorrentId);
        Set(hkcu, Caps + @"\URLAssociations", "magnet", MagnetId);
        Set(hkcu, Registered, "Goatload", Caps);
    }

    public static void Unregister(RegistryKey hkcu)
    {
        hkcu.DeleteSubKeyTree(Classes + TorrentId, false);
        hkcu.DeleteSubKeyTree(Classes + MagnetId, false);
        using (var k = hkcu.OpenSubKey(Classes + ".torrent", writable: true))
        {
            if (k?.GetValue(null) as string == TorrentId) k.DeleteValue("", false);
            using var o = k?.OpenSubKey("OpenWithProgids", writable: true);
            o?.DeleteValue(TorrentId, false);
        }
        // Our .torrent key is ours alone once nothing is left in it.
        using (var k = hkcu.OpenSubKey(Classes + ".torrent"))
        {
            var o = k?.OpenSubKey("OpenWithProgids");
            var empty = k != null && k.GetValueNames().Length == 0 && k.SubKeyCount == 1 && o != null && o.GetValueNames().Length == 0 && o.SubKeyCount == 0;
            o?.Dispose();
            if (empty) { k!.Dispose(); hkcu.DeleteSubKeyTree(Classes + ".torrent", false); }
        }
        if (Get(hkcu, Classes + @"magnet\shell\open\command")?.Contains("Goatload", StringComparison.OrdinalIgnoreCase) == true)
            hkcu.DeleteSubKeyTree(Classes + "magnet", false);
        hkcu.DeleteSubKeyTree(Caps, false);
        using var reg = hkcu.OpenSubKey(Registered, writable: true);
        reg?.DeleteValue("Goatload", false);
    }

    public static HandlerState State(RegistryKey hkcu, string exePath)
    {
        var ours = $"\"{exePath}\" \"%1\"";
        if (Get(hkcu, Classes + @"Goatload.Torrent\shell\open\command") != ours
            || Get(hkcu, Classes + ".torrent") != TorrentId
            || Get(hkcu, Classes + @"magnet\shell\open\command") != ours) return HandlerState.NotRegistered;
        var t = Get(hkcu, TorrentChoice, "ProgId");
        var m = Get(hkcu, MagnetChoice, "ProgId");
        return (t != null && t != TorrentId) || (m != null && m != MagnetId) ? HandlerState.TakenByOther : HandlerState.Ours;
    }

    private static void ProgId(RegistryKey hkcu, string id, string name, string exe, string cmd, bool urlProtocol)
    {
        Set(hkcu, Classes + id, null, name);
        if (urlProtocol) Set(hkcu, Classes + id, "URL Protocol", "");
        Set(hkcu, Classes + id + @"\DefaultIcon", null, $"\"{exe}\",0");
        Set(hkcu, Classes + id + @"\shell\open\command", null, cmd);
    }

    private static void Set(RegistryKey hkcu, string key, string? name, string value)
    {
        using var k = hkcu.CreateSubKey(key);
        k.SetValue(name ?? "", value);
    }

    private static string? Get(RegistryKey hkcu, string key, string? name = null)
    {
        using var k = hkcu.OpenSubKey(key);
        return k?.GetValue(name) as string;
    }
}
