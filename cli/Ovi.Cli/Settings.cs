namespace Ovi.Cli;

/// <summary>The server to talk to and the key to send it.</summary>
public sealed record Settings(Uri Server, string Key)
{
    /// <summary>
    /// Only https is accepted, except for a server on this machine (localhost or 127.0.0.1) so development works.
    /// A key sent over plain http would be readable on the network.
    /// </summary>
    public static Uri ParseServer(string text, string source)
    {
        if (!Uri.TryCreate(text.Trim(), UriKind.Absolute, out var uri) || (uri.Scheme != Uri.UriSchemeHttp && uri.Scheme != Uri.UriSchemeHttps))
            throw new UsageException($"The server from {source} must be a web address such as https://getovi.link (got \"{text}\").");
        if (uri.Scheme == Uri.UriSchemeHttp && uri.Host is not ("localhost" or "127.0.0.1"))
            throw new UsageException($"The server from {source} uses http://, which would send your API key unencrypted. Use https://. (Only localhost and 127.0.0.1 may use http.)");
        if (!string.IsNullOrEmpty(uri.UserInfo) || !string.IsNullOrEmpty(uri.Query) || !string.IsNullOrEmpty(uri.Fragment) || uri.AbsolutePath != "/")
            throw new UsageException($"The server from {source} must be just the site's address, without a path, query or login (got \"{text}\").");
        return uri;
    }

    /// <summary>
    /// Highest wins: the <c>--server</c> flag, then the OVI_URL and OVI_API_KEY environment variables, then the config
    /// file. There is deliberately no <c>--key</c> flag: command lines are visible to other users and in shell history.
    /// </summary>
    public static Settings Resolve(CliContext ctx, string? serverFlag)
    {
        var stored = Config.Load(ctx);
        var (serverText, source) =
            serverFlag is { Length: > 0 } ? (serverFlag, "--server")
            : ctx.GetEnv("OVI_URL") is { Length: > 0 } env ? (env, "OVI_URL")
            : stored?.Server is { Length: > 0 } saved ? (saved, ctx.ConfigPath)
            : (null, "");
        if (serverText is null) throw new CliFailure("No server is configured. Run `ovi login`, or set OVI_URL.", ExitCode.Unreachable);

        var key = ctx.GetEnv("OVI_API_KEY") is { Length: > 0 } envKey ? envKey : stored?.ApiKey;
        if (string.IsNullOrWhiteSpace(key)) throw new CliFailure("No API key is configured. Run `ovi login`, or set OVI_API_KEY.", ExitCode.Unreachable);
        return new Settings(ParseServer(serverText, source), key.Trim());
    }
}
