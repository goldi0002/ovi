using System.Reflection;

namespace Ovi.Cli;

/// <summary>The command-line tool: parses the command line and runs one command. Returns the process exit code.</summary>
public static class OviCli
{
    public static string Version { get; } =
        (typeof(OviCli).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion ?? "0.0.0").Split('+')[0];

    public const string Usage = """
        ovi: shorten links on an Ovi server.

        Usage:
          ovi login [--server URL]
          ovi shorten <url>... [--code CODE] [--expires WHEN] [--copy] [--json]
          ovi list [--limit N] [--search TEXT] [--json]
          ovi delete <code> [--yes]

        shorten:
          Several URLs, or "-" to read one URL per line from standard input, are made together
          (up to 25, all or nothing). --code is for a single URL.
          --expires takes a date (2030-01-01), a time (2030-01-01T09:00:00Z) or a span (12h, 30d, 2w).

        Settings (highest first): --server, the OVI_URL and OVI_API_KEY environment variables, then the file
        saved by `ovi login`.

        Exit codes: 0 done, 1 the server refused (or you cancelled), 2 wrong usage, 3 no server or key
        configured, or the server can't be reached.

        Docs: https://goldi0002.github.io/ovi/cli/
        """;

    public static async Task<int> RunAsync(string[] argv, CliContext ctx, CancellationToken ct = default)
    {
        try
        {
            var args = Args.Parse(argv);
            if (args.Has("--version")) { ctx.Out.WriteLine($"ovi {Version}"); return ExitCode.Success; }
            if (args.Command is null || args.Command == "help")
            {
                var asked = args.Has("--help") || args.Has("-h") || args.Command == "help";
                (asked ? ctx.Out : ctx.Err).WriteLine(Usage);
                return asked ? ExitCode.Success : ExitCode.Usage;
            }
            if (args.Has("--help") || args.Has("-h")) { ctx.Out.WriteLine(Usage); return ExitCode.Success; }

            switch (args.Command)
            {
                case "login": await Commands.LoginAsync(args, ctx, ct); break;
                case "shorten": await Commands.ShortenAsync(args, ctx, ct); break;
                case "list": await Commands.ListAsync(args, ctx, ct); break;
                case "delete": await Commands.DeleteAsync(args, ctx, ct); break;
                default: throw new UsageException($"Unknown command \"{args.Command}\". Run `ovi --help`.");
            }
            return ExitCode.Success;
        }
        catch (CliFailure failure)
        {
            ctx.Err.WriteLine($"ovi: {failure.Message}");
            return failure.ExitCode;
        }
        catch (OperationCanceledException)
        {
            ctx.Err.WriteLine("ovi: cancelled.");
            return ExitCode.Refused;
        }
    }
}
