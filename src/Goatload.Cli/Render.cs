using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Goatload.Core.Commands;
using Goatload.Core.Files;

namespace Goatload.Cli;

/// <summary>A command's JSON answer, for people: tables for lists, "key  value" lines for one thing.</summary>
internal static class Render
{
    private const int MaxCell = 48;
    public static readonly JsonSerializerOptions Indented = new() { WriteIndented = true };

    public static string Human(CommandDef c, JsonNode? result) => result switch
    {
        null => "",
        JsonArray a => Table(a, c.Columns),
        JsonObject o when o.Count == 1 && o["message"] is JsonValue m => m.ToString(),
        JsonObject o => Lines(o),
        _ => result.ToString(),
    };

    public static string Table(JsonArray rows, IReadOnlyList<string>? columns)
    {
        if (rows.Count == 0) return "Nothing here.";
        var cols = columns ?? [.. rows.OfType<JsonObject>().SelectMany(o => o.Where(p => p.Value is not (JsonArray or JsonObject)).Select(p => p.Key)).Distinct()];
        // The last column is never cut: it can run on to the edge.
        var cells = rows.OfType<JsonObject>().Select(o => cols.Select((k, i) => i == cols.Count - 1 ? Format(k, o[k], inTable: true) : Cut(Format(k, o[k], inTable: true))).ToArray()).ToList();
        var heads = cols.Select(Header).ToArray();
        var widths = heads.Select((h, i) => Math.Max(h.Length, cells.Count == 0 ? 0 : cells.Max(r => r[i].Length))).ToArray();
        var sb = new StringBuilder();
        void Line(string[] r) => sb.AppendLine(string.Join("  ", r.Select((v, i) => i == r.Length - 1 ? v : v.PadRight(widths[i]))).TrimEnd());
        Line(heads);
        foreach (var r in cells) Line(r);
        return sb.ToString().TrimEnd();
    }

    private static string Lines(JsonObject o)
    {
        var sb = new StringBuilder();
        var width = o.Where(p => p.Key != "message").Select(p => Header(p.Key).Length).DefaultIfEmpty(0).Max();
        foreach (var (k, v) in o)
        {
            if (k == "message") continue;
            switch (v)
            {
                case JsonArray { Count: 0 }:
                    break;
                case JsonArray a:
                    sb.AppendLine(Header(k) + ":");
                    foreach (var item in a) sb.AppendLine("  " + (item is JsonObject io ? string.Join(", ", io.Select(p => $"{p.Key} {Format(p.Key, p.Value)}")) : Format(k, item)));
                    break;
                case JsonObject n:
                    sb.AppendLine(Header(k).PadRight(width) + "  " + string.Join(", ", n.Select(p => $"{p.Key} {Format(p.Key, p.Value)}")));
                    break;
                default:
                    sb.AppendLine(Header(k).PadRight(width) + "  " + Format(k, v));
                    break;
            }
        }
        if (o["message"] is JsonValue m) sb.AppendLine(m.ToString());
        return sb.ToString().TrimEnd();
    }

    /// <summary>sizeBytes -> Size, speedBps -> Speed, alreadyThere -> Already there.</summary>
    public static string Header(string key)
    {
        var k = key.EndsWith("Bytes", StringComparison.Ordinal) && key.Length > 5 ? key[..^5]
            : key.EndsWith("Bps", StringComparison.Ordinal) && key.Length > 3 ? key[..^3] : key;
        var sb = new StringBuilder();
        foreach (var ch in k)
        {
            if (char.IsUpper(ch)) sb.Append(' ').Append(char.ToLowerInvariant(ch));
            else sb.Append(ch);
        }
        var s = sb.ToString();
        return s.Length == 0 ? s : char.ToUpperInvariant(s[0]) + s[1..];
    }

    /// <param name="inTable">A speed of 0 is left blank in a table, as in the main window.</param>
    public static string Format(string key, JsonNode? v, bool inTable = false)
    {
        switch (v?.GetValueKind())
        {
            case null or JsonValueKind.Null: return "";
            case JsonValueKind.True: return "yes";
            case JsonValueKind.False: return "no";
            case JsonValueKind.String: return v.GetValue<string>();
            case not JsonValueKind.Number: return v.ToJsonString();
        }
        var d = double.Parse(v.ToJsonString(), CultureInfo.InvariantCulture);
        if (key.EndsWith("Bytes", StringComparison.Ordinal)) return Units.Size((long)d);
        if (key.EndsWith("Bps", StringComparison.Ordinal)) return d > 0 || !inTable ? Units.Speed((long)d) : "";
        if (key == "progress") return d.ToString("0.0", CultureInfo.InvariantCulture) + "%";
        return d.ToString(CultureInfo.InvariantCulture);
    }

    private static string Cut(string s) => s.Length <= MaxCell ? s : s[..(MaxCell - 1)] + "…";
}
