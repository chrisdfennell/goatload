using System.Text;
using System.Text.Json.Nodes;
using Goatload.Core.Commands;

namespace Goatload.Cli;

/// <summary>goatload &lt;command&gt; [arguments] [--json] [--yes] [--help]: one catalog command, sent to the running app.</summary>
internal static class Cli
{
    private static readonly Dictionary<string, string> GroupTitles = new()
    {
        [""] = "Downloads",
        ["grab"] = "Grab a whole page",
        ["video"] = "Video",
        ["torrent"] = "Torrents",
        ["settings"] = "Settings",
        ["extension"] = "Browser extension",
        ["app"] = "The app",
        ["private"] = "Private (after goatload private unlock)",
    };

    /// <summary>Exit codes: 0 done, then <see cref="CommandError"/>'s values.</summary>
    public static async Task<int> RunAsync(string[] argv, TextWriter stdout, TextWriter stderr, Func<string, string?>? readPin = null)
    {
        var json = argv.Contains("--json");
        var yes = argv.Contains("--yes");
        var help = argv.Contains("--help") || argv.Contains("-h");
        var words = argv.Where(a => a is not ("--json" or "--yes" or "--help" or "-h")).ToList();

        if (words.Count == 0 || words is ["help"]) { stdout.WriteLine(MainHelp()); return 0; }
        if (words is ["--version"]) { stdout.WriteLine("goatload " + typeof(Catalog).Assembly.GetName().Version?.ToString(3)); return 0; }
        if (words[0] == "help") { words.RemoveAt(0); help = true; }

        var (c, used) = Catalog.Resolve(words);
        if (c == null)
        {
            var group = words[0].ToLowerInvariant();
            if (Catalog.Groups.Contains(group))
            {
                (help ? stdout : stderr).WriteLine(GroupHelp(group));
                return help ? 0 : (int)CommandError.Usage;
            }
            stderr.WriteLine($"Goatload has no command \"{string.Join(' ', words.Take(2))}\". See: goatload --help");
            return (int)CommandError.Usage;
        }
        if (help) { stdout.WriteLine(CommandHelp(c)); return 0; }

        JsonObject args;
        try { args = Absolutize(c, Args.FromArgv(c, words[used..])); }
        catch (CommandException e) { stderr.WriteLine(e.Message); return (int)e.Code; }

        if (c.Destructive && !yes)
        {
            stderr.WriteLine($"{c.Summary} Nothing was done: add --yes to go ahead.");
            return (int)CommandError.Usage;
        }

        // grab without --yes: show what it would queue (its list command, same filters) and queue nothing.
        var preview = c.Flags.HasFlag(CommandFlags.Confirm) && !yes;
        if (preview)
        {
            var list = Catalog.Find(c.Name + " list")!;
            args = new JsonObject([.. args.Where(p => list.Args.Any(a => a.Name == p.Key)).Select(p => KeyValuePair.Create(p.Key, p.Value?.DeepClone()))]);
            c = list;
        }

        var msg = new JsonObject { ["type"] = "cmd", ["name"] = c.Name, ["args"] = args };
        if (c.Pin != PinPrompt.None)
        {
            readPin ??= ReadPin;
            if (c.Pin is PinPrompt.Pin or PinPrompt.PinAndNewPin)
            {
                if (readPin(c.Pin == PinPrompt.Pin ? "PIN: " : "Old PIN: ") is not { } pin) return NoTerminal(stderr);
                msg["pin"] = pin;
            }
            if (c.Pin is PinPrompt.NewPin or PinPrompt.PinAndNewPin)
            {
                if (readPin("New PIN (4 to 8 digits): ") is not { } pin || readPin("New PIN again: ") is not { } again) return NoTerminal(stderr);
                if (pin != again) { stderr.WriteLine("The two PINs don't match. Nothing was changed."); return (int)CommandError.Usage; }
                msg["newPin"] = pin;
            }
        }
        var token = Session.Load();
        if (token != null) msg["token"] = token;

        var reply = await AppLink.SendAsync(msg, TimeSpan.FromMinutes(2));
        if (reply == null)
        {
            stderr.WriteLine("Goatload isn't running and couldn't be started. Start it from the Start menu, then try again.");
            return (int)CommandError.Unreachable;
        }
        if (reply["ok"]?.GetValue<bool>() != true)
        {
            var code = reply["code"]?.GetValue<int>() ?? (int)CommandError.Failed;
            if (code == (int)CommandError.Locked && token != null) Session.Delete(); // it ran out
            stderr.WriteLine(reply["error"]?.GetValue<string>() ?? "Goatload couldn't do that.");
            return code;
        }

        var result = reply["result"];
        if (result is JsonObject o && o["token"] is JsonValue t)
        {
            Session.Save(t.GetValue<string>());
            o.Remove("token");
        }
        if (c.Name == "private lock") Session.Delete();
        var text = json ? (result?.ToJsonString(Render.Indented) ?? "null") : Render.Human(c, result);
        if (text.Length > 0) stdout.WriteLine(text);
        if (preview && result is JsonArray { Count: > 0 } rows)
            (json ? stderr : stdout).WriteLine($"Nothing was queued yet: add --yes to download {(rows.Count == 1 ? "this file" : $"these {rows.Count} files")}.");
        return 0;
    }

    private static int NoTerminal(TextWriter stderr)
    {
        stderr.WriteLine("The PIN is typed at a prompt, so this needs a terminal (not piped input).");
        return (int)CommandError.Usage;
    }

    /// <summary>A path means the folder it was typed in: the app runs elsewhere.</summary>
    private static JsonObject Absolutize(CommandDef c, JsonObject args)
    {
        foreach (var a in c.Args.Where(a => a.Hint == "path" && args[a.Name] is JsonValue))
            args[a.Name] = Path.GetFullPath(args[a.Name]!.GetValue<string>());
        if (c.Name == "torrent add" && args["source"]?.GetValue<string>() is { } s && !s.StartsWith("magnet:", StringComparison.OrdinalIgnoreCase))
            args["source"] = Path.GetFullPath(s);
        return args;
    }

    /// <summary>No echo, so the PIN never shows; null when there's no terminal to type it in.</summary>
    private static string? ReadPin(string prompt)
    {
        if (Console.IsInputRedirected) return null;
        Console.Error.Write(prompt);
        var sb = new StringBuilder();
        while (true)
        {
            var k = Console.ReadKey(intercept: true);
            if (k.Key == ConsoleKey.Enter) break;
            if (k.Key == ConsoleKey.Backspace) { if (sb.Length > 0) sb.Length--; }
            else if (!char.IsControl(k.KeyChar)) sb.Append(k.KeyChar);
        }
        Console.Error.WriteLine();
        return sb.ToString();
    }

    private static string Signature(CommandDef c) => Args.Usage(c)["goatload ".Length..];

    public static string MainHelp()
    {
        var sb = new StringBuilder();
        sb.AppendLine("Goatload from the command line. The app runs in the tray (it starts if it isn't running); these commands drive it.");
        sb.AppendLine();
        sb.AppendLine("Usage: goatload <command> [arguments] [--json] [--yes] [--help]");
        foreach (var (group, title) in GroupTitles)
        {
            sb.AppendLine().AppendLine(title);
            foreach (var c in Catalog.All.Where(c => c.Group == group))
                sb.AppendLine($"  {c.Name,-22}  {c.Summary}");
        }
        sb.AppendLine();
        sb.AppendLine("On every command:");
        sb.AppendLine("  --json    Print the answer as JSON, for scripts.");
        sb.AppendLine("  --yes     Go ahead with a command that deletes something, or queue what grab lists.");
        sb.AppendLine("  --help    Show the command's arguments.");
        sb.AppendLine();
        sb.AppendLine("goatload mcp runs an MCP server on stdin and stdout, so an AI assistant can use Goatload.");
        sb.AppendLine("It never sees private downloads.");
        sb.AppendLine();
        sb.Append("Exit codes: 0 done, 1 failed, 2 wrong usage, 3 Goatload can't be reached, 4 no such download, 5 private is locked.");
        return sb.ToString();
    }

    public static string GroupHelp(string group)
    {
        var sb = new StringBuilder($"goatload {group} <command>");
        sb.AppendLine().AppendLine();
        foreach (var c in Catalog.Group(group)) sb.AppendLine($"  {Signature(c)}").AppendLine($"      {c.Summary}");
        return sb.ToString().TrimEnd();
    }

    public static string CommandHelp(CommandDef c)
    {
        var sb = new StringBuilder("Usage: ").AppendLine(Args.Usage(c)).AppendLine().AppendLine(c.Summary);
        if (c.Args.Count > 0) sb.AppendLine();
        foreach (var a in c.Args)
        {
            var name = a.Positional ? $"<{a.Name}>" : "--" + a.Name;
            var help = a.Help + (a.Choices is { Count: <= 16 } ch && c.Name != "settings get" && c.Name != "settings set" ? $" One of: {string.Join(", ", ch)}." : "");
            if (a.PrivateOnly) help += " (Needs goatload private unlock.)";
            sb.AppendLine($"  {name,-16}  {help}");
        }
        if (c.Pin != PinPrompt.None) sb.AppendLine().AppendLine("The PIN is asked for at a prompt and never shows.");
        if (c.Destructive) sb.AppendLine().AppendLine("This deletes something: add --yes to go ahead.");
        if (c.Flags.HasFlag(CommandFlags.Confirm)) sb.AppendLine().AppendLine("Without --yes it only lists the files it would download.");
        return sb.ToString().TrimEnd();
    }
}
