using System.Net;

namespace Ovi.Cli;

/// <summary>
/// Everything the CLI touches outside itself: the console, the environment, the config file, the network and the
/// clipboard. The real program uses <see cref="Default"/>; tests pass fakes, so no test needs a terminal or a server.
/// </summary>
public sealed class CliContext
{
    public required TextReader In { get; init; }
    public required TextWriter Out { get; init; }
    public required TextWriter Err { get; init; }
    public required Func<string, string?> GetEnv { get; init; }
    public required string ConfigPath { get; init; }
    public required Func<HttpClient> CreateHttp { get; init; }
    public required IClipboard Clipboard { get; init; }
    public required Func<DateTimeOffset> Now { get; init; }

    /// <summary>True when input comes from a pipe or file, so there is nobody to prompt.</summary>
    public required bool InputRedirected { get; init; }

    /// <summary>Reads one line without echoing it (the API key). Reads a plain line when input is redirected.</summary>
    public required Func<string?> ReadSecret { get; init; }

    public static CliContext Default() => new()
    {
        In = Console.In,
        Out = Console.Out,
        Err = Console.Error,
        GetEnv = Environment.GetEnvironmentVariable,
        ConfigPath = Config.DefaultPath(Environment.GetEnvironmentVariable),
        CreateHttp = CreateDefaultHttp,
        Clipboard = new SystemClipboard(),
        Now = () => DateTimeOffset.UtcNow,
        InputRedirected = Console.IsInputRedirected,
        ReadSecret = ReadSecretFromConsole,
    };

    /// <summary>
    /// Redirects are never followed: the key travels in a header, and a redirect could carry it to another host.
    /// Cookies are off too, so nothing is kept between calls.
    /// </summary>
    public static SocketsHttpHandler CreateHandler() => new()
    {
        AllowAutoRedirect = false,
        UseCookies = false,
        UseProxy = true,
        AutomaticDecompression = DecompressionMethods.All,
    };

    private static HttpClient CreateDefaultHttp()
    {
        var http = new HttpClient(CreateHandler(), disposeHandler: true) { Timeout = TimeSpan.FromSeconds(30) };
        http.DefaultRequestHeaders.UserAgent.ParseAdd($"ovi-cli/{OviCli.Version}");
        return http;
    }

    private static string? ReadSecretFromConsole()
    {
        if (Console.IsInputRedirected) return Console.ReadLine();
        var text = new System.Text.StringBuilder();
        while (true)
        {
            var key = Console.ReadKey(intercept: true);
            if (key.Key == ConsoleKey.Enter) { Console.Error.WriteLine(); return text.ToString(); }
            if (key.Key == ConsoleKey.Backspace) { if (text.Length > 0) text.Length--; }
            else if (!char.IsControl(key.KeyChar)) text.Append(key.KeyChar);
        }
    }
}
