namespace Ovi.Cli;

/// <summary>A parsed command line: <c>ovi &lt;command&gt; [options] [arguments]</c>.</summary>
public sealed class Args
{
    private static readonly HashSet<string> ValueOptions = ["--server", "--code", "--expires", "--limit", "--search"];
    private static readonly HashSet<string> FlagOptions = ["--copy", "--json", "--yes", "-y", "--help", "-h", "--version"];

    public string? Command { get; private init; }
    public List<string> Positional { get; } = [];
    public Dictionary<string, string> Values { get; } = [];
    public HashSet<string> Flags { get; } = [];

    public bool Has(string flag) => Flags.Contains(flag);
    public string? Value(string option) => Values.GetValueOrDefault(option);

    public static Args Parse(string[] args)
    {
        var parsed = new Args { Command = args.Length > 0 && !args[0].StartsWith('-') ? args[0] : null };
        var optionsEnded = false;
        for (var i = parsed.Command is null ? 0 : 1; i < args.Length; i++)
        {
            var arg = args[i];
            if (optionsEnded || arg == "-" || !arg.StartsWith('-')) { parsed.Positional.Add(arg); continue; }
            if (arg == "--") { optionsEnded = true; continue; }

            var equals = arg.IndexOf('=');
            var name = equals > 0 ? arg[..equals] : arg;
            if (FlagOptions.Contains(name))
            {
                if (equals > 0) throw new UsageException($"{name} doesn't take a value.");
                parsed.Flags.Add(name);
            }
            else if (ValueOptions.Contains(name))
            {
                string value;
                if (equals > 0) value = arg[(equals + 1)..];
                else if (i + 1 < args.Length) value = args[++i];
                else throw new UsageException($"{name} needs a value.");
                parsed.Values[name] = value;
            }
            else throw new UsageException($"Unknown option {name}. Run `ovi --help`.");
        }
        return parsed;
    }

    /// <summary>Refuses options the command doesn't use, so a typo or a misplaced flag is never silently ignored.</summary>
    public void Allow(string command, params string[] allowed)
    {
        foreach (var option in Values.Keys.Concat(Flags))
            if (option is not ("--help" or "-h") && !allowed.Contains(option))
                throw new UsageException($"ovi {command} doesn't use {option}. Run `ovi {command} --help`.");
    }
}
