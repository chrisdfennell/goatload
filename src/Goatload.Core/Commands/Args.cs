using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace Goatload.Core.Commands;

/// <summary>What went wrong, as the command line's exit code.</summary>
public enum CommandError { Failed = 1, Usage = 2, Unreachable = 3, NotFound = 4, Locked = 5 }

/// <summary>A command that can't be done; the message is meant for the person (or the AI) as is.</summary>
public sealed class CommandException(CommandError code, string message) : Exception(message)
{
    public CommandError Code { get; } = code;
}

/// <summary>A command's arguments after <see cref="Args.FromJson"/> checked them against the catalog.</summary>
public sealed class ParsedArgs(Dictionary<string, object> values)
{
    public string? Text(string name) => values.TryGetValue(name, out var v) ? (string)v : null;
    public long? Int(string name) => values.TryGetValue(name, out var v) ? (long)v : null;
    public double? Number(string name) => values.TryGetValue(name, out var v) ? (double)v : null;
    public bool Flag(string name) => values.TryGetValue(name, out var v) && (bool)v;
    public IReadOnlyList<string> List(string name) => values.TryGetValue(name, out var v) ? (List<string>)v : [];
    public IReadOnlyList<long> Ints(string name) => values.TryGetValue(name, out var v) ? (List<long>)v : [];
    public bool Has(string name) => values.ContainsKey(name);
}

public static class Args
{
    /// <summary>
    /// Command line words after the command name: positionals in order (the last may be a list and takes the rest),
    /// <c>--name value</c>, <c>--name=value</c>, bare <c>--flag</c>. A list option may repeat or hold commas.
    /// </summary>
    public static JsonObject FromArgv(CommandDef c, IReadOnlyList<string> argv)
    {
        var o = new JsonObject();
        var positionals = c.Args.Where(a => a.Positional).ToList();
        var next = 0;
        for (var i = 0; i < argv.Count; i++)
        {
            var w = argv[i];
            if (w.StartsWith("--", StringComparison.Ordinal) && w.Length > 2)
            {
                var (name, inline) = w.IndexOf('=') is > 2 and var eq ? (w[2..eq], w[(eq + 1)..]) : (w[2..], null);
                var a = c.Args.FirstOrDefault(x => x.Name == name && !x.Positional)
                    ?? throw Usage(c, $"{c.Name} has no option --{name}.");
                if (a.Type == ArgType.Bool)
                {
                    o[a.Name] = inline == null || (Bool(inline) ?? throw Usage(c, $"--{name} is on or off."));
                    continue;
                }
                var value = inline ?? (i + 1 < argv.Count ? argv[++i] : throw Usage(c, $"--{name} needs a value."));
                if (a.Type is ArgType.List or ArgType.IntList)
                {
                    var list = o[a.Name] as JsonArray ?? [];
                    foreach (var part in a.Commas ? SplitList(value) : [value]) list.Add(part);
                    o[a.Name] = list;
                }
                else o[a.Name] = Scalar(c, a, value);
                continue;
            }
            if (next >= positionals.Count) throw Usage(c, $"Didn't expect \"{w}\".");
            var p = positionals[next];
            if (p.Type is ArgType.List or ArgType.IntList)
            {
                var list = o[p.Name] as JsonArray ?? [];
                list.Add(w);
                o[p.Name] = list;
            }
            else
            {
                o[p.Name] = Scalar(c, p, w);
                next++;
            }
        }
        // Checks what's required and the choices, the same way the app will.
        FromJson(c, JsonSerializer.SerializeToElement(o));
        return o;
    }

    private static JsonNode Scalar(CommandDef c, Arg a, string s) => a.Type switch
    {
        ArgType.Int => long.TryParse(s, NumberStyles.Integer, CultureInfo.InvariantCulture, out var n) ? JsonValue.Create(n)
            : throw Usage(c, $"{a.Name} must be a whole number."),
        ArgType.Number => double.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out var d) ? JsonValue.Create(d)
            : throw Usage(c, $"{a.Name} must be a number."),
        _ => JsonValue.Create(s),
    };

    /// <summary>The trust boundary: whatever arrives on the pipe is checked against the catalog before a handler sees it.</summary>
    public static ParsedArgs FromJson(CommandDef c, JsonElement args)
    {
        var values = new Dictionary<string, object>();
        if (args.ValueKind is not (JsonValueKind.Object or JsonValueKind.Undefined or JsonValueKind.Null))
            throw Usage(c, "Arguments must be an object.");
        if (args.ValueKind == JsonValueKind.Object)
        {
            foreach (var p in args.EnumerateObject())
            {
                var a = c.Args.FirstOrDefault(x => x.Name == p.Name) ?? throw Usage(c, $"{c.Name} has no argument {p.Name}.");
                if (p.Value.ValueKind == JsonValueKind.Null) continue;
                values[a.Name] = Value(c, a, p.Value);
            }
        }
        foreach (var a in c.Args.Where(a => a.Required))
            if (!values.TryGetValue(a.Name, out var v) || v is System.Collections.ICollection { Count: 0 })
                throw Usage(c, $"{c.Name} needs {(a.Positional ? $"<{a.Name}>" : "--" + a.Name)}.");
        return new ParsedArgs(values);
    }

    private static object Value(CommandDef c, Arg a, JsonElement v)
    {
        switch (a.Type)
        {
            case ArgType.Int:
                if (v.ValueKind == JsonValueKind.Number && v.TryGetInt64(out var n)) return n;
                if (v.ValueKind == JsonValueKind.String && long.TryParse(v.GetString(), NumberStyles.Integer, CultureInfo.InvariantCulture, out n)) return n;
                throw Usage(c, $"{a.Name} must be a whole number.");
            case ArgType.Number:
                if (v.ValueKind == JsonValueKind.Number) return v.GetDouble();
                if (v.ValueKind == JsonValueKind.String && double.TryParse(v.GetString(), NumberStyles.Float, CultureInfo.InvariantCulture, out var d)) return d;
                throw Usage(c, $"{a.Name} must be a number.");
            case ArgType.Bool:
                return v.ValueKind switch
                {
                    JsonValueKind.True => true,
                    JsonValueKind.False => false,
                    JsonValueKind.String when Bool(v.GetString()!) is { } b => b,
                    _ => throw Usage(c, $"{a.Name} is true or false."),
                };
            case ArgType.IntList:
                // A bare number too: callers from before it took several ids send {"id": 3}.
                var raw = v.ValueKind switch
                {
                    JsonValueKind.Array => v.EnumerateArray().SelectMany(x => x.ValueKind switch
                    {
                        JsonValueKind.Number => [x.GetRawText()],
                        JsonValueKind.String => SplitList(x.GetString()!),
                        _ => throw Usage(c, $"{a.Name} is a list of whole numbers."),
                    }),
                    JsonValueKind.Number => [v.GetRawText()],
                    JsonValueKind.String => SplitList(v.GetString()!),
                    _ => throw Usage(c, $"{a.Name} is a list of whole numbers."),
                };
                return raw.Select(s => long.TryParse(s, NumberStyles.Integer, CultureInfo.InvariantCulture, out var id) ? id
                    : throw Usage(c, $"{a.Name} must be whole numbers.")).ToList();
            case ArgType.List:
                IEnumerable<string> Split(string s) => a.Commas ? SplitList(s) : [s];
                var items = v.ValueKind switch
                {
                    JsonValueKind.Array => v.EnumerateArray().Select(x => x.ValueKind switch
                    {
                        JsonValueKind.String => x.GetString()!,
                        JsonValueKind.Number => x.GetRawText(),
                        _ => throw Usage(c, $"{a.Name} is a list of text."),
                    }).SelectMany(Split),
                    JsonValueKind.String => Split(v.GetString()!),
                    _ => throw Usage(c, $"{a.Name} is a list."),
                };
                return items.ToList();
            default:
                if (v.ValueKind != JsonValueKind.String) throw Usage(c, $"{a.Name} is text.");
                var s = v.GetString()!;
                if (a.Choices == null) return s;
                return a.Choices.FirstOrDefault(x => x.Equals(s, StringComparison.OrdinalIgnoreCase))
                    ?? throw Usage(c, $"{a.Name} is one of: {string.Join(", ", a.Choices)}.");
        }
    }

    private static IEnumerable<string> SplitList(string s) => s.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);

    public static bool? Bool(string s) => s.Trim().ToLowerInvariant() switch
    {
        "on" or "true" or "yes" or "1" => true,
        "off" or "false" or "no" or "0" => false,
        _ => null,
    };

    public static CommandException Usage(CommandDef c, string message) => new(CommandError.Usage, message + " Usage: " + Usage(c));

    /// <summary>Like <c>goatload torrent start &lt;id&gt; [--files &lt;list&gt;] [--later]</c>.</summary>
    public static string Usage(CommandDef c)
    {
        var sb = new StringBuilder("goatload ").Append(c.Name);
        foreach (var a in c.Args.Where(a => a.Positional))
        {
            var w = $"<{a.Name}>" + (a.Type is ArgType.List or ArgType.IntList ? "..." : "");
            sb.Append(' ').Append(a.Required ? w : $"[{w}]");
        }
        foreach (var a in c.Args.Where(a => !a.Positional))
            sb.Append(" [--").Append(a.Name).Append(a.Type == ArgType.Bool ? "" : $" <{Hint(a)}>").Append(']');
        return sb.ToString();
    }

    public static string Hint(Arg a) => a.Hint ?? a.Type switch
    {
        ArgType.Int or ArgType.Number or ArgType.IntList => "n",
        ArgType.List => "list",
        _ => a.Choices != null ? a.Name : "text",
    };
}
