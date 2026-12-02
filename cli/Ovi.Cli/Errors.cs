namespace Ovi.Cli;

/// <summary>Exit codes, as documented in docs/cli.md.</summary>
public static class ExitCode
{
    public const int Success = 0;
    /// <summary>The server refused the request (4xx or 5xx), or the person cancelled a delete.</summary>
    public const int Refused = 1;
    public const int Usage = 2;
    /// <summary>No server or key is configured, or the server can't be reached.</summary>
    public const int Unreachable = 3;
}

/// <summary>Stops the command with a message on stderr and an exit code.</summary>
public class CliFailure(string message, int exitCode) : Exception(message)
{
    public int ExitCode { get; } = exitCode;
}

/// <summary>The command line was wrong; exit code 2.</summary>
public sealed class UsageException(string message) : CliFailure(message, Ovi.Cli.ExitCode.Usage);
