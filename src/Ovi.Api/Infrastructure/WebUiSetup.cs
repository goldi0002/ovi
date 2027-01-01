using System.Net;
using System.Text.RegularExpressions;
using Microsoft.Net.Http.Headers;
using Ovi.Api.Data;
using Ovi.Api.Links;
using Ovi.Api.Security;

namespace Ovi.Api.Infrastructure;

/// <summary>
/// Serves the React UI (built into wwwroot from /web) at "/". Vite's hashed /assets files
/// are cached for a year; index.html is always revalidated so deploys show up immediately.
/// </summary>
public static partial class WebUiSetup
{
    /// <summary>Pages that search engines may index, besides the home page: the guides, the privacy policy and the terms.</summary>
    public static readonly string[] PublicPages = [.. PageMeta.Guides.Keys, "/privacy", "/terms"];

    /// <summary>
    /// Paths the React app handles itself; each returns index.html. A one-segment page must also be a
    /// reserved code (see CodeGenerator); pages under /links need not be, since codes never contain "/".
    /// </summary>
    public static readonly string[] Pages = ["/", "/links", "/links/analytics", "/links/qr-codes", "/admin", "/report", "/profile", "/privacy", "/terms", .. PageMeta.Guides.Keys];

    public static void UseOviWebUi(this WebApplication app)
    {
        var index = app.Environment.WebRootFileProvider.GetFileInfo("index.html");
        if (!index.Exists)
        {
            app.Logger.LogInformation("No web UI found in wwwroot; serving the API only.");
            return;
        }

        // The build is part of the deployed image and doesn't change while the server runs, so read it once rather than
        // from disk on every page request.
        string indexHtml;
        using (var reader = new StreamReader(index.CreateReadStream())) indexHtml = reader.ReadToEnd();

        app.UseStaticFiles(new StaticFileOptions
        {
            OnPrepareResponse = ctx =>
            {
                ctx.Context.Response.Headers[HeaderNames.XContentTypeOptions] = "nosniff";
                var path = ctx.Context.Request.Path;
                if (path.StartsWithSegments("/assets"))
                    ctx.Context.Response.Headers[HeaderNames.CacheControl] = "public, max-age=31536000, immutable";
                // The service worker and the manifest must always be revalidated, or an update can't reach installed copies.
                else if (path.Equals("/sw.js", StringComparison.Ordinal) || path.Equals("/manifest.webmanifest", StringComparison.Ordinal))
                    ctx.Context.Response.Headers[HeaderNames.CacheControl] = "no-cache";
            }
        });

        app.Services.GetRequiredService<WebUiIndex>().Html = indexHtml;

        IResult ServeIndex(HttpContext ctx, ShortUrlBuilder urls) => RenderIndex(ctx, urls, indexHtml);

        // The UI's pages. Each path here must also be a reserved code (see CodeGenerator),
        // since these literal routes win over the short-code redirect route.
        foreach (var page in Pages)
            app.MapGet(page, ServeIndex).ExcludeFromDescription();

        // A link-in-bio page. The UI shows it; RenderIndex marks it noindex, since it isn't in PublicPages. Its own title and
        // links go into the HTML too, since these pages are made to be shared and link previews don't run the UI.
        app.MapGet("/b/{handle:regex(^[A-Za-z0-9_-]{{3,32}}$)}", async (string handle, HttpContext ctx, ShortUrlBuilder urls, AppDbContext db, ILogger<WebUiIndex> log) =>
        {
            PageMeta? meta = null;
            try { meta = await BioEndpoints.ShareMetaAsync(db, handle); }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                // The page still loads, and says itself that its links couldn't be read.
                log.LogWarning(ex, "Couldn't read a bio page for its share card");
            }
            return RenderIndex(ctx, urls, indexHtml, meta: meta);
        }).RequireRateLimiting(RateLimits.Redirect).ExcludeFromDescription();

        // robots.txt and sitemap.xml are built per request so the URLs are right on whatever
        // address this server answers on: no domain is baked into the build.
        app.MapGet("/robots.txt", (HttpContext ctx) =>
        {
            ctx.Response.Headers[HeaderNames.CacheControl] = "public, max-age=3600";
            return Results.Text($"""
                # Ovi, a URL shortener. Pages that aren't for search say so themselves (X-Robots-Tag: noindex), which a
                # crawler can only read if it may fetch them, so they are not listed here.
                User-agent: *
                Allow: /
                Disallow: /api/
                Disallow: /auth/

                # Answer engines are welcome to read and cite the public pages.
                User-agent: GPTBot
                User-agent: OAI-SearchBot
                User-agent: ChatGPT-User
                User-agent: PerplexityBot
                User-agent: ClaudeBot
                User-agent: Google-Extended
                Allow: /
                Disallow: /api/
                Disallow: /auth/

                Sitemap: {Origin(ctx)}/sitemap.xml
                """, "text/plain; charset=utf-8");
        }).ExcludeFromDescription();

        app.MapGet("/sitemap.xml", (HttpContext ctx) =>
        {
            ctx.Response.Headers[HeaderNames.CacheControl] = "public, max-age=3600";
            return Results.Text($"""
                <?xml version="1.0" encoding="UTF-8"?>
                <urlset xmlns="http://www.sitemaps.org/schemas/sitemap/0.9">
                  <url>
                    <loc>{Origin(ctx)}/</loc>
                    <changefreq>weekly</changefreq>
                    <priority>1.0</priority>
                  </url>
                  <url>
                    <loc>{Origin(ctx)}/qr-code-generator</loc>
                  </url>
                  <url>
                    <loc>{Origin(ctx)}/self-host</loc>
                  </url>
                  <url>
                    <loc>{Origin(ctx)}/utm-link-builder</loc>
                  </url>
                  <url>
                    <loc>{Origin(ctx)}/bulk-url-shortener</loc>
                  </url>
                  <url>
                    <loc>{Origin(ctx)}/bitly-alternative</loc>
                  </url>
                  <url>
                    <loc>{Origin(ctx)}/url-shortener-api</loc>
                  </url>
                  <url>
                    <loc>{Origin(ctx)}/privacy</loc>
                  </url>
                  <url>
                    <loc>{Origin(ctx)}/terms</loc>
                  </url>
                </urlset>
                """, "application/xml; charset=utf-8");
        }).ExcludeFromDescription();
    }

    /// <summary>
    /// The UI's index.html with the security headers and per-request head tags. <paramref name="extraHead"/> is trusted
    /// markup added to the head (never built from request data); <paramref name="status"/> and <paramref name="cacheControl"/>
    /// let a caller serve the same page under another status, as the dead-link page does.
    /// </summary>
    internal static IResult RenderIndex(HttpContext ctx, ShortUrlBuilder urls, string indexHtml,
        string? extraHead = null, int? status = null, string cacheControl = "no-cache", PageMeta? meta = null)
    {
        var headers = ctx.Response.Headers;
        headers[HeaderNames.CacheControl] = cacheControl;
        headers[HeaderNames.XContentTypeOptions] = "nosniff";
        headers["Referrer-Policy"] = "strict-origin-when-cross-origin";
        headers[HeaderNames.ContentSecurityPolicy] = ContentSecurityPolicy(urls);
        // The home page, the guides and the two legal pages belong in a search index; the others are someone's own data.
        var isHome = ctx.Request.Path.Equals("/", StringComparison.Ordinal);
        if (!isHome && !PublicPages.Contains(ctx.Request.Path.Value!)) headers["X-Robots-Tag"] = "noindex, follow";

        // The head's canonical link and og:url must be absolute, and the address differs per
        // deployment, so they are added here rather than baked into the build.
        var origin = Origin(ctx);
        var html = indexHtml;
        var path = ctx.Request.Path.Value!;
        meta ??= PageMeta.For(path);
        // The questions are on the home page only, and structured data must describe the page it is on.
        if (!isHome) html = FaqData().Replace(html, "");
        if (meta is not null) html = Describe(html, meta);

        var image = origin + (meta?.Image ?? PageMeta.DefaultImage);
        var imageAlt = WebUtility.HtmlEncode(meta?.ImageAlt ?? PageMeta.DefaultImageAlt);
        var extra = $"<meta property=\"og:image\" content=\"{image}\"><meta property=\"og:image:width\" content=\"1200\">" +
                    $"<meta property=\"og:image:height\" content=\"630\"><meta property=\"og:image:alt\" content=\"{imageAlt}\">" +
                    $"<meta name=\"twitter:image\" content=\"{image}\"><meta name=\"twitter:image:alt\" content=\"{imageAlt}\">";
        if (TwitterHandle(ctx.RequestServices.GetRequiredService<IConfiguration>()) is { } handle)
            extra += $"<meta name=\"twitter:site\" content=\"{handle}\">";
        if (isHome || PublicPages.Contains(path))
            extra += $"<link rel=\"canonical\" href=\"{origin}{path}\"><meta property=\"og:url\" content=\"{origin}{path}\">";

        html = html.Replace("</head>", extra + extraHead + "</head>", StringComparison.OrdinalIgnoreCase);

        return Results.Text(html, "text/html; charset=utf-8", System.Text.Encoding.UTF8, status);
    }

    /// <summary>App:TwitterHandle as "@name", or null when it isn't set or isn't a handle.</summary>
    internal static string? TwitterHandle(IConfiguration config)
    {
        var name = config["App:TwitterHandle"]?.Trim().TrimStart('@');
        return name is not null && Handle().IsMatch(name) ? "@" + name : null;
    }

    [GeneratedRegex(@"\A[A-Za-z0-9_]{1,15}\z")]
    private static partial Regex Handle();

    [GeneratedRegex("""\s*<script type="application/ld\+json" id="faq-data">.*?</script>""", RegexOptions.Singleline)]
    private static partial Regex FaqData();

    [GeneratedRegex("<noscript>.*?</noscript>", RegexOptions.Singleline)]
    private static partial Regex Noscript();

    /// <summary>Swaps the title, the description (and the share-card copies of them) and the no-JavaScript text for the page's own.</summary>
    private static string Describe(string html, PageMeta meta)
    {
        var title = WebUtility.HtmlEncode(meta.Title);
        var description = WebUtility.HtmlEncode(meta.Description);
        html = Regex.Replace(html, "<title>.*?</title>", _ => $"<title>{title}</title>", RegexOptions.Singleline);
        foreach (var (attribute, name, value) in new[]
                 {
                     ("name", "description", description), ("property", "og:title", title), ("property", "og:description", description),
                     ("name", "twitter:title", title), ("name", "twitter:description", description),
                 })
            html = Regex.Replace(html, $"""<meta\s+{attribute}="{name}"\s+content="[^"]*"\s*/?>""",
                _ => $"""<meta {attribute}="{name}" content="{value}" />""");
        return Noscript().Replace(html, _ => $"<noscript>{meta.Body}</noscript>");
    }

    /// <summary>The address this request arrived on, which is the address crawlers should see.</summary>
    private static string Origin(HttpContext ctx) => $"{ctx.Request.Scheme}://{ctx.Request.Host}";

    /// <summary>
    /// Same-origin only, except QR images, which load from the public short-URL origin
    /// (it differs from the UI's origin when a custom domain is configured).
    /// </summary>
    private static string ContentSecurityPolicy(ShortUrlBuilder urls)
    {
        var imgSources = "'self' data:";
        if (urls.ConfiguredBaseUrl is { } baseUrl) imgSources += " " + baseUrl.GetLeftPart(UriPartial.Authority);
        return $"default-src 'self'; script-src 'self'; style-src 'self'; img-src {imgSources}; " +
               "connect-src 'self'; frame-ancestors 'none'; base-uri 'none'; form-action 'self'";
    }
}
