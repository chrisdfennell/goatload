namespace Goatload.Core.Aria2;

public interface IAria2
{
    /// <param name="options">Values are string, or string[] for repeatable options such as "header".</param>
    Task<string> AddUriAsync(IReadOnlyList<string> uris, IReadOnlyDictionary<string, object> options);
    Task<string> AddTorrentAsync(byte[] torrent, IReadOnlyDictionary<string, object> options);
    Task<Aria2Status> TellStatusAsync(string gid);
    Task<IReadOnlyList<Aria2Status>> TellAllAsync();
    Task PauseAsync(string gid);
    Task UnpauseAsync(string gid);
    Task RemoveAsync(string gid);
    Task RemoveDownloadResultAsync(string gid);
    Task<IReadOnlyList<Aria2File>> GetFilesAsync(string gid);
    Task ChangeOptionAsync(string gid, IReadOnlyDictionary<string, string> o);
    Task ChangeGlobalOptionAsync(IReadOnlyDictionary<string, string> o);
    Task<string> GetVersionAsync();
    Task ShutdownAsync();
}
