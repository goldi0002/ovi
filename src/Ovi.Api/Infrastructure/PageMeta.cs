namespace Ovi.Api.Infrastructure;

/// <summary>
/// What a search engine, a link preview or a reader without JavaScript gets about a page: its title, its description,
/// its share image and a short text version. Title and description are plain text, encoded when they are written out.
/// </summary>
/// <param name="Body">Trusted HTML (never request or user data that isn't already encoded) for the page's noscript block.</param>
/// <param name="Image">The share image's path. Every image is 1200x630.</param>
public sealed record PageMeta(string Title, string Description, string Body, string Image = PageMeta.DefaultImage)
{
    public const string DefaultImage = "/og.png";
    public const string DefaultImageAlt = "Ovi: short links with QR codes and click stats that don't track people";

    /// <summary>The share images show the page's own headline, so its title describes them.</summary>
    public string ImageAlt => Image == DefaultImage ? DefaultImageAlt : Title;

    private const string MoreLinks = """
        <p>More from Ovi: <a href="/">shorten a link</a>, <a href="/qr-code-generator">QR code generator</a>, <a href="/utm-link-builder">UTM link builder</a>, <a href="/bulk-url-shortener">bulk URL shortener</a>, <a href="/self-host">self-hosting</a>, <a href="/bitly-alternative">a Bitly alternative</a> and <a href="/url-shortener-api">the API</a>.</p>
        """;

    /// <summary>The guides: public pages written to answer a search, each with its own share image. The UI is in GuidePages.tsx.</summary>
    public static readonly IReadOnlyDictionary<string, PageMeta> Guides = new Dictionary<string, PageMeta>
    {
        ["/qr-code-generator"] = new(
            "Free QR code generator with a short link — no sign-up · Ovi",
            "Make a QR code for any URL in a second, free and without an account. It points to a short link, so it scans easily and you can see how often it was scanned.",
            $"""
            <h1>Free QR code generator</h1>
            <p>Paste a URL and get a QR code you can download as a PNG, without an account. You can style it with your colours and logo and download an SVG.</p>
            <h2>Why the QR code points to a short link</h2>
            <p>A long URL makes a dense QR code that is harder to scan. A short link makes a sparser one. After you sign in you can change where the link goes without reprinting the code, and see how many times it was opened.</p>
            <h2>Before you print one</h2>
            <p>Links made without an account expire, and then so does the QR code. For anything printed, sign in with Google or GitHub and leave the expiry empty.</p>
            {MoreLinks}
            """,
            "/og/qr-code-generator.png"),
        ["/self-host"] = new(
            "Self-host a URL shortener with Docker Compose · Ovi",
            "Open-source URL shortener with analytics and QR codes. Run your own with Docker Compose: one container and a Postgres database, in about two minutes.",
            $"""
            <h1>Self-host a URL shortener</h1>
            <p>Ovi is free, open-source software (AGPL-3.0). Run it on your own server with Docker Compose: one container and a Postgres database, on amd64 or ARM64, including a Raspberry Pi 4 or 5.</p>
            <p>You get short links with custom codes and expiry dates, a QR code for every link, click stats that store no IP addresses, bulk shortening, sign-in with Google or GitHub, and an admin dashboard.</p>
            <h2>Run it in about two minutes</h2>
            <p>Download docker-compose.yml and .env.example, set OVI_PUBLIC_URL, OVI_API_KEY and POSTGRES_PASSWORD, and run docker compose up -d.</p>
            <h2>Put it on your own domain</h2>
            <p>Put a reverse proxy with TLS, such as Caddy or nginx, in front, and tell Ovi to trust it.</p>
            <p>The <a href="https://goldi0002.github.io/ovi/self-host/">setup guide</a> and the <a href="https://github.com/goldi0002/ovi">source</a> are on GitHub.</p>
            {MoreLinks}
            """,
            "/og/self-host.png"),
        ["/utm-link-builder"] = new(
            "Free UTM link builder with a short link and QR code · Ovi",
            "Add utm_source, utm_medium and utm_campaign to any URL, then shorten it and get a QR code. Free, no sign-up, and the click stats don't track people.",
            $"""
            <h1>Free UTM link builder</h1>
            <p>Tag a URL with its campaign source, medium and name, then shorten it and get a QR code, without an account. Your analytics can then tell which post, email or poster sent each visit.</p>
            <h2>What the tags mean</h2>
            <ul>
            <li>utm_source: who sent the visit, such as newsletter or twitter.</li>
            <li>utm_medium: the kind of channel, such as email, social or print.</li>
            <li>utm_campaign: the name of the campaign, such as spring-sale.</li>
            <li>utm_term and utm_content: optional, for a paid keyword or to tell two links in one message apart.</li>
            </ul>
            {MoreLinks}
            """,
            "/og/utm-link-builder.png"),
        ["/bulk-url-shortener"] = new(
            "Free bulk URL shortener with CSV upload · Ovi",
            "Shorten up to 25 URLs at once, paste a list or upload a CSV, then copy them all or download the results. Free with a Google or GitHub sign-in.",
            $"""
            <h1>Bulk URL shortener</h1>
            <p>Paste up to 25 URLs, one per line, and get all the short links at once. Copy them together or download a CSV. It is free, and needs a sign-in with Google or GitHub.</p>
            <h2>Upload a CSV</h2>
            <p>A file with the header url,code,expires_at chooses a code or an expiry date for each link.</p>
            <h2>Limits</h2>
            <p>A batch holds 25 links at most. If any line is wrong, nothing is created and each problem is listed.</p>
            {MoreLinks}
            """,
            "/og/bulk-url-shortener.png"),
        ["/bitly-alternative"] = new(
            "Open-source Bitly alternative, no sign-up or ads · Ovi",
            "A Bitly alternative with no ads, no sign-up for a quick link and no IP addresses stored. Open source and self-hostable, with an honest comparison.",
            $"""
            <h1>A Bitly alternative that doesn't track your visitors</h1>
            <p>Ovi makes short links with QR codes and click stats, like the hosted services do. The differences: it is open source, you can run your own copy, and a click records no IP address.</p>
            <h2>No sign-up, no ads</h2>
            <p>Paste a URL and get a short link and QR code without an account. Ovi shows no ads. Links made without an account expire, and click stats need a sign-in.</p>
            <h2>Where a hosted service may suit you better</h2>
            <p>Ovi has no teams or shared workspaces, no custom domain per account on the hosted site, no click location and no integrations with other tools.</p>
            {MoreLinks}
            """,
            "/og/bitly-alternative.png"),
        ["/url-shortener-api"] = new(
            "A free URL shortener API with curl examples · Ovi",
            "Create, list, edit and measure short links over HTTP with a personal API key. Free, JSON in and out, with curl examples for every call.",
            $"""
            <h1>A free URL shortener API</h1>
            <p>Sign in with Google or GitHub, make a personal API key on your profile, and send it in the X-Api-Key header. A key works for your own links only.</p>
            <ul>
            <li>POST /api/links shortens a URL. Only "url" is needed.</li>
            <li>POST /api/links/bulk shortens up to 25 URLs at once.</li>
            <li>GET /api/links lists your links, and GET /api/links/CODE/stats gives a link's clicks.</li>
            <li>PATCH and DELETE /api/links/CODE change or remove a link.</li>
            <li>GET /CODE/qr is the link's QR code as a PNG.</li>
            </ul>
            {MoreLinks}
            """,
            "/og/url-shortener-api.png"),
    };

    /// <summary>The other public pages with a title of their own.</summary>
    public static readonly IReadOnlyDictionary<string, PageMeta> Others = new Dictionary<string, PageMeta>
    {
        ["/privacy"] = new(
            "Privacy policy · Ovi",
            "What Ovi stores and what it doesn't: a click keeps only the time, the referring site, a device type and a browser type. No IP addresses.",
            $"""
            <h1>Privacy policy</h1>
            <p>A click on a short link stores only the time, the referring site, a device type and a browser type: no IP address and no full user agent. The full policy needs JavaScript to show.</p>
            {MoreLinks}
            """),
        ["/terms"] = new(
            "Terms of use · Ovi",
            "The rules for using Ovi's hosted link shortener: what you may link to, what gets a link removed, and what to expect from a free service.",
            $"""
            <h1>Terms of use</h1>
            <p>The rules for using this link shortener. The full terms need JavaScript to show.</p>
            {MoreLinks}
            """),
        ["/report"] = new(
            "Report a harmful short link · Ovi",
            "Seen an Ovi link that scams, infects or spams people? Report it here. You don't need an account, and nothing about you is stored.",
            $"""
            <h1>Report a link</h1>
            <p>Seen an Ovi link that tries to scam, infect or spam people? Tell the admin with the form on this page, which needs JavaScript. You don't need an account.</p>
            {MoreLinks}
            """),
    };

    /// <summary>The page's own details, or null for the home page and the pages that show someone's own data.</summary>
    public static PageMeta? For(string path) => Guides.GetValueOrDefault(path) ?? Others.GetValueOrDefault(path);
}
