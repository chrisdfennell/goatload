using System.Globalization;
using System.Net.Http.Json;
using System.Text.Json.Nodes;

namespace Goatload.Core.Aria2;

public sealed class Aria2Client(HttpClient http, int port, string secret) : IAria2
{
    private static readonly string[] StatusKeys =
        ["gid", "status", "totalLength", "completedLength", "downloadSpeed", "uploadLength", "uploadSpeed", "connections",
         "bitfield", "numPieces", "errorCode", "errorMessage", "seeder", "infoHash", "followedBy", "bittorrent"];

    private readonly Uri _endpoint = new($"http://127.0.0.1:{port}/jsonrpc");
    private long _nextId;

    public async Task<string> AddUriAsync(IReadOnlyList<string> uris, IReadOnlyDictionary<string, object> options) =>
        (await CallAsync("aria2.addUri", new JsonArray([.. uris.Select(u => (JsonNode)u)]), Options(options)))!.GetValue<string>();

    public async Task<string> AddTorrentAsync(byte[] torrent, IReadOnlyDictionary<string, object> options) =>
        (await CallAsync("aria2.addTorrent", Convert.ToBase64String(torrent), new JsonArray(), Options(options)))!.GetValue<string>();

    public async Task<Aria2Status> TellStatusAsync(string gid) =>
        ParseStatus((await CallAsync("aria2.tellStatus", gid, Keys()))!);

    public async Task<IReadOnlyList<Aria2Status>> TellAllAsync()
    {
        JsonObject Call(string method, params JsonNode[] args) =>
            new() { ["methodName"] = method, ["params"] = new JsonArray([(JsonNode)$"token:{secret}", .. args]) };

        var calls = new JsonArray(
            Call("aria2.tellActive", Keys()),
            Call("aria2.tellWaiting", 0, 1000, Keys()),
            Call("aria2.tellStopped", 0, 1000, Keys()));
        var result = (await CallRawAsync("system.multicall", calls))!.AsArray();

        var all = new List<Aria2Status>();
        foreach (var item in result)
        {
            // Each entry is [list] on success or a {code, message} fault.
            if (item is JsonObject fault)
                throw new Aria2Exception((int?)fault["code"] ?? -1, (string?)fault["message"] ?? "multicall fault");
            foreach (var s in item![0]!.AsArray()) all.Add(ParseStatus(s!));
        }
        return all;
    }

    public Task PauseAsync(string gid) => CallAsync("aria2.forcePause", gid);
    public Task UnpauseAsync(string gid) => CallAsync("aria2.unpause", gid);
    public Task RemoveAsync(string gid) => CallAsync("aria2.forceRemove", gid);
    public Task RemoveDownloadResultAsync(string gid) => CallAsync("aria2.removeDownloadResult", gid);

    public async Task<IReadOnlyList<Aria2File>> GetFilesAsync(string gid) =>
        (await CallAsync("aria2.getFiles", gid))!.AsArray().Select(f => new Aria2File(
            (int)Num(f, "index"), (string?)f!["path"] ?? "", Num(f, "length"), Num(f, "completedLength"),
            (string?)f["selected"] == "true")).ToList();

    public Task ChangeOptionAsync(string gid, IReadOnlyDictionary<string, string> o) =>
        CallAsync("aria2.changeOption", gid, Options(o.ToDictionary(kv => kv.Key, kv => (object)kv.Value)));

    public Task ChangeGlobalOptionAsync(IReadOnlyDictionary<string, string> o) =>
        CallAsync("aria2.changeGlobalOption", Options(o.ToDictionary(kv => kv.Key, kv => (object)kv.Value)));

    public async Task<string> GetVersionAsync() => (string)(await CallAsync("aria2.getVersion"))!["version"]!;

    public Task ShutdownAsync() => CallAsync("aria2.shutdown");

    private static JsonArray Keys() => new([.. StatusKeys.Select(k => (JsonNode)k)]);

    private static JsonObject Options(IReadOnlyDictionary<string, object> options)
    {
        var o = new JsonObject();
        foreach (var (k, v) in options)
            o[k] = v switch
            {
                string s => s,
                IEnumerable<string> list => new JsonArray([.. list.Select(x => (JsonNode)x)]),
                _ => throw new ArgumentException($"aria2 option '{k}' must be a string or string[]"),
            };
        return o;
    }

    private Task<JsonNode?> CallAsync(string method, params JsonNode[] args) =>
        CallRawAsync(method, [(JsonNode)$"token:{secret}", .. args]);

    private async Task<JsonNode?> CallRawAsync(string method, params JsonNode[] args)
    {
        var body = new JsonObject
        {
            ["jsonrpc"] = "2.0",
            ["id"] = Interlocked.Increment(ref _nextId).ToString(CultureInfo.InvariantCulture),
            ["method"] = method,
            ["params"] = new JsonArray(args),
        };
        using var resp = await http.PostAsync(_endpoint, new StringContent(body.ToJsonString(), System.Text.Encoding.UTF8, "application/json"));
        // aria2 answers errors with HTTP 400 and a JSON body, so parse whatever comes back.
        var reply = await resp.Content.ReadFromJsonAsync<JsonObject>()
                    ?? throw new Aria2Exception(-1, $"empty reply to {method}");
        if (reply["error"] is JsonObject err)
            throw new Aria2Exception((int?)err["code"] ?? -1, (string?)err["message"] ?? "aria2 error");
        return reply["result"];
    }

    private static long Num(JsonNode? n, string key) =>
        long.TryParse((string?)n?[key], NumberStyles.Integer, CultureInfo.InvariantCulture, out var v) ? v : 0;

    private static Aria2Status ParseStatus(JsonNode n) => new(
        (string?)n["gid"] ?? "",
        (string?)n["status"] ?? "",
        Num(n, "totalLength"), Num(n, "completedLength"), Num(n, "downloadSpeed"),
        Num(n, "uploadLength"), Num(n, "uploadSpeed"), (int)Num(n, "connections"),
        (string?)n["bitfield"], (int)Num(n, "numPieces"),
        (string?)n["errorCode"], (string?)n["errorMessage"],
        (string?)n["seeder"] == "true", (string?)n["infoHash"],
        n["followedBy"] is JsonArray fb ? fb.Select(x => (string)x!).ToList() : [],
        (string?)n["bittorrent"]?["info"]?["name"]);
}
