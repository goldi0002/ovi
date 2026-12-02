using System.Net;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace Ovi.Cli;

public sealed record ApiResponse(HttpStatusCode Status, string Body, int? RetryAfterSeconds)
{
    public bool IsSuccess => (int)Status is >= 200 and < 300;
}

/// <summary>Calls the Ovi API. The key is set on each request as <c>X-Api-Key</c> and appears nowhere else.</summary>
public sealed class ApiClient(HttpClient http, Uri server, string key)
{
    public async Task<ApiResponse> SendAsync(HttpMethod method, string pathAndQuery, object? body, CancellationToken ct)
    {
        using var request = new HttpRequestMessage(method, new Uri(server, pathAndQuery));
        request.Headers.TryAddWithoutValidation("X-Api-Key", key);
        request.Headers.Accept.ParseAdd("application/json");
        if (body is not null)
            request.Content = new StringContent(JsonSerializer.Serialize(body, JsonOptions), Encoding.UTF8, "application/json");

        HttpResponseMessage response;
        try
        {
            response = await http.SendAsync(request, HttpCompletionOption.ResponseContentRead, ct);
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or IOException)
        {
            // The message names the host and the reason, never a header.
            throw new CliFailure($"Can't reach {server.Host}: {ex.Message}", ExitCode.Unreachable);
        }

        using (response)
        {
            var status = response.StatusCode;
            if ((int)status is >= 300 and < 400)
                throw new CliFailure($"{server.Host} redirected the request ({(int)status}). The server address is probably wrong; the key is not sent anywhere else.", ExitCode.Unreachable);
            var text = await response.Content.ReadAsStringAsync(ct);
            int? retryAfter = response.Headers.RetryAfter?.Delta is { } delta ? (int)Math.Ceiling(delta.TotalSeconds) : null;
            return new ApiResponse(status, text, retryAfter);
        }
    }

    public static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    /// <summary>Turns a refusal into one line per problem, using the server's RFC 7807 body when there is one.</summary>
    public static string ErrorText(ApiResponse response)
    {
        var lines = new List<string>();
        try
        {
            if (JsonNode.Parse(response.Body) is JsonObject problem)
            {
                if (problem["errors"] is JsonObject errors)
                    foreach (var (field, messages) in errors)
                        if (messages is JsonArray list)
                            lines.AddRange(list.Select(m => $"{field}: {m}"));
                if (lines.Count == 0 && problem["title"]?.GetValue<string>() is { Length: > 0 } title) lines.Add(title);
            }
        }
        catch (Exception ex) when (ex is JsonException or InvalidOperationException) { /* Not JSON: fall back below. */ }

        if (lines.Count == 0) lines.Add($"The server answered {(int)response.Status} {response.Status}.");
        if (response.Status == HttpStatusCode.Unauthorized)
            lines.Add("Check your API key, or run `ovi login` again.");
        if (response.Status == HttpStatusCode.TooManyRequests && response.RetryAfterSeconds is { } seconds)
            lines.Add($"Try again in {seconds} s.");
        return string.Join(Environment.NewLine, lines);
    }

    /// <summary>The body of a successful call, or a refusal (exit code 1) with the server's reasons.</summary>
    public static string Ensure(ApiResponse response) =>
        response.IsSuccess ? response.Body : throw new CliFailure(ErrorText(response), ExitCode.Refused);
}
