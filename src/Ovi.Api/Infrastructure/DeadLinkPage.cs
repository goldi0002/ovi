using Microsoft.Net.Http.Headers;
using Ovi.Api.Security;

namespace Ovi.Api.Infrastructure;

/// <summary>Why a short link can't be followed. The names are what the UI reads from the page's ovi-link-state meta tag.</summary>
public enum DeadLinkState { NotFound, Expired, Disabled }

/// <summary>Holds the built index.html once the web UI is set up; <see cref="Html"/> is null when there is no UI (API only).</summary>
public sealed class WebUiIndex
{
    public string? Html { get; set; }
}

/// <summary>
/// A browser that follows a dead short link gets the UI's friendly page, with the real status code. API clients and
/// the UI's own fetches (which send X-Ovi-Request) keep the JSON problem response.
/// </summary>
public static class DeadLinkPage
{
    /// <summary>Returns the HTML page for a browser, otherwise <paramref name="json"/>; either way the answer varies by Accept.</summary>
    public static IResult Respond(HttpContext ctx, DeadLinkState state, IResult json)
    {
        ctx.Response.Headers.Append("Vary", "Accept");
        var index = ctx.RequestServices.GetRequiredService<WebUiIndex>().Html;
        if (index is null || !WantsHtml(ctx.Request)) return json;

        // The value comes from this fixed set, never from the request, so the code can't be reflected into the page.
        var value = state switch
        {
            DeadLinkState.Expired => "expired",
            DeadLinkState.Disabled => "disabled",
            _ => "not-found",
        };
        var status = state == DeadLinkState.NotFound ? StatusCodes.Status404NotFound : StatusCodes.Status410Gone;
        return WebUiSetup.RenderIndex(ctx, ctx.RequestServices.GetRequiredService<ShortUrlBuilder>(), index,
            $"<meta name=\"ovi-link-state\" content=\"{value}\">", status, "no-store");
    }

    /// <summary>
    /// True when the client asks for text/html itself (not */* or a lookalike type) with a quality above zero, and no
    /// application/json entry ranks higher. The UI's own requests (X-Ovi-Request) always get JSON.
    /// </summary>
    internal static bool WantsHtml(HttpRequest request)
    {
        if (request.Headers.ContainsKey(CallerFilter.CsrfHeader)) return false;
        IList<MediaTypeHeaderValue> accept;
        try { accept = request.GetTypedHeaders().Accept; }
        catch (Exception) { return false; }

        double Best(string type) => accept
            .Where(a => a.MediaType.Equals(type, StringComparison.OrdinalIgnoreCase))
            .Select(a => a.Quality ?? 1.0)
            .DefaultIfEmpty(0)
            .Max();

        var html = Best("text/html");
        return html > 0 && Best("application/json") <= html;
    }
}
