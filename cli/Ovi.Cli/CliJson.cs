using System.Text.Json;
using System.Text.Json.Serialization;

namespace Ovi.Cli;

/// <summary>The body of <c>POST /api/links</c>.</summary>
public sealed record CreateLinkRequest(string Url, string? CustomCode, string? ExpiresAt);

/// <summary>The body of <c>POST /api/links/bulk</c>.</summary>
public sealed record BulkLinksRequest(IReadOnlyList<string> Urls, string? ExpiresAt);

/// <summary>
/// Generated JSON code for the few types the tool writes or reads, so the published binary can be trimmed:
/// reflection-based serialisation can't be analysed by the trimmer.
/// </summary>
[JsonSourceGenerationOptions(PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase, WriteIndented = false)]
[JsonSerializable(typeof(CreateLinkRequest))]
[JsonSerializable(typeof(BulkLinksRequest))]
[JsonSerializable(typeof(StoredConfig))]
internal sealed partial class CliJson : JsonSerializerContext
{
    /// <summary>The same generated code, indented, for the config file.</summary>
    public static readonly CliJson Indented = new(new JsonSerializerOptions { WriteIndented = true, PropertyNamingPolicy = JsonNamingPolicy.CamelCase });
}
