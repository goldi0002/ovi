using System.Net;
using System.Text;

namespace Ovi.Cli.Tests;

/// <summary>A request the CLI sent, captured when it was sent.</summary>
public sealed record Sent(HttpMethod Method, Uri Uri, string? ApiKey, string Body);

/// <summary>Answers each request from a queue of replies, and remembers what was asked.</summary>
public sealed class FakeServer : HttpMessageHandler
{
    private readonly Queue<Func<HttpRequestMessage, HttpResponseMessage>> _replies = new();
    public List<Sent> Requests { get; } = [];

    public FakeServer Reply(HttpStatusCode status, string body = "", int? retryAfter = null) =>
        Reply(_ =>
        {
            var response = new HttpResponseMessage(status) { Content = new StringContent(body, Encoding.UTF8, "application/json") };
            if (retryAfter is { } seconds) response.Headers.RetryAfter = new(TimeSpan.FromSeconds(seconds));
            return response;
        });

    public FakeServer Reply(Func<HttpRequestMessage, HttpResponseMessage> reply) { _replies.Enqueue(reply); return this; }

    public FakeServer Throw(Exception exception) => Reply(_ => throw exception);

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        var body = request.Content is null ? "" : await request.Content.ReadAsStringAsync(cancellationToken);
        Requests.Add(new Sent(request.Method, request.RequestUri!, request.Headers.TryGetValues("X-Api-Key", out var keys) ? keys.Single() : null, body));
        if (_replies.Count == 0) throw new InvalidOperationException($"Unexpected request: {request.Method} {request.RequestUri}");
        return _replies.Dequeue()(request);
    }
}

public sealed class FakeClipboard : IClipboard
{
    public bool Available { get; set; } = true;
    public List<string> Copied { get; } = [];
    public bool TryCopy(string text) { if (Available) Copied.Add(text); return Available; }
}

/// <summary>A CLI with a fake server, clipboard, environment and a config file in a temporary folder.</summary>
public sealed class Harness : IDisposable
{
    public const string Key = "ovi_test_key_0123456789abcdef0123";
    public const string Server = "https://ovi.example";
    public static readonly DateTimeOffset Now = new(2026, 1, 1, 12, 0, 0, TimeSpan.Zero);

    private readonly string _directory = Path.Combine(Path.GetTempPath(), "ovi-cli-tests-" + Guid.NewGuid().ToString("N"));
    public FakeServer Fake { get; } = new();
    public FakeClipboard Clipboard { get; } = new();
    public Dictionary<string, string?> Env { get; } = [];
    public StringWriter Out { get; } = new();
    public StringWriter Err { get; } = new();
    public string Input { get; set; } = "";
    public bool InputRedirected { get; set; } = true;
    public string? SecretTyped { get; set; }
    public string ConfigPath => Path.Combine(_directory, "ovi", "config.json");

    /// <summary>A harness that is already signed in, through the environment.</summary>
    public static Harness SignedIn()
    {
        var harness = new Harness();
        harness.Env["OVI_URL"] = Server;
        harness.Env["OVI_API_KEY"] = Key;
        return harness;
    }

    public Task<int> RunAsync(params string[] args)
    {
        // One reader serves both the prompts and the hidden key prompt, like a real terminal or pipe.
        var input = new StringReader(Input);
        return OviCli.RunAsync(args, new CliContext
    {
        In = input,
        Out = Out,
        Err = Err,
        GetEnv = name => Env.GetValueOrDefault(name),
        ConfigPath = ConfigPath,
        CreateHttp = () => new HttpClient(Fake, disposeHandler: false),
        Clipboard = Clipboard,
        Now = () => Now,
        InputRedirected = InputRedirected,
        ReadSecret = () => SecretTyped ?? input.ReadLine(),
        });
    }

    public string AllOutput => Out + Environment.NewLine + Err;

    public static string Link(string code, string url = "https://example.com/long", string? expiresAt = null, int clicks = 0) =>
        $$"""{"code":"{{code}}","shortUrl":"{{Server}}/{{code}}","qrCodeUrl":"{{Server}}/{{code}}/qr","url":"{{url}}","clicks":{{clicks}},"createdAt":"2026-01-01T00:00:00Z","lastClickedAt":null,"expiresAt":{{(expiresAt is null ? "null" : $"\"{expiresAt}\"")}}}""";

    public void Dispose()
    {
        if (Directory.Exists(_directory)) Directory.Delete(_directory, recursive: true);
    }
}
