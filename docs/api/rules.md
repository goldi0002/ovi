# Rules and limits

## Validation

- URLs are trimmed, then must be absolute `http` or `https` with a host and no spaces, at most 2048 characters (also after encoding).
- The stored URL is the ASCII form: punycode host, percent-encoded path, so it is always safe to send in a `Location` header. Control characters and bidi overrides are refused.
- A URL can't contain a user name or password (`https://bank.example@evil.example` is a phishing trick).
- A URL can't point back at the shortener, or at a site in `Links:BlockedHosts` or one an admin [blocked from the dashboard](../admins.md#blocked-sites).
- A URL can't point at this machine or a private network: loopback, private, link-local (including the cloud metadata address `169.254.169.254`), carrier-grade NAT, multicast and reserved IP addresses, in any spelling (`http://3232235777/` is `192.168.1.1`), names with no dot (`http://intranet/`) and names ending in `localhost`, `.local`, `.internal`, `.lan` or `.home.arpa`. A short link to one of these makes the visitor's browser call their own router, dev server or cloud metadata service. A server used only on a private network can allow them with `Links:AllowPrivateHosts`. Like Safe Browsing, this is checked when a link is made or changed, so existing links keep working.
- When `SafeBrowsing:ApiKey` is set, a URL that Google Safe Browsing flags as unsafe is refused with 400 under `url` (see [Abuse protection](../abuse-protection.md)).
- A custom code is 3 to 32 characters of letters, digits, `-` or `_`, and only for signed-in users and the admin. It can't be a reserved word (`api`, `auth`, `swagger`, `openapi`, `health`, `qr`, `assets`, `links`, `admin`, `report`, `profile`, `privacy`, `terms`, `qr-code-generator`, `self-host`, `utm-link-builder`, `bitly-alternative`, `url-shortener-api`). Each page of the web app is reserved, so a short link can never hide one.
- `expiresAt` must be in the future and at most 10 years away. Anonymous links expire after 30 days by default, and can't be set to last longer.
- Request bodies over 64 KB are refused.
- Tags: see [Tags](#tags) below.
- Hosts are compared in one normal form (punycode, lowercase, no trailing dot), so `Evil.COM.` matches a block on `evil.com`. The blocklist also applies when a link is visited: links made before a site was blocked return 410. A link or link-in-bio entry is only ever redirected to an `http` or `https` address: if a stored URL is anything else (which the API never stores, but a row changed in the database directly could hold), the visit returns 410 like a disabled link, and so does its QR code.

## Tags

Signed-in users can label their own links with tags and filter **My Links** by one.

- A link has at most 10 tags. Each is 1 to 32 characters of letters `a`-`z`, digits, `-` or `_`, with no spaces. Other characters (accented or non-Latin letters, emoji, commas) are refused with 400 under `tags`, so two tags that look alike are always the same tag.
- Tags are trimmed and lowercased, repeats are dropped, and they are stored sorted: `[" Work", "launch", "WORK"]` is stored as `["launch", "work"]`. The limit of 10 counts tags after that.
- Tags belong to the link's owner. Only callers with an account (a browser session or a personal API key) can set them; links made anonymously or with the admin API key have none. Other people, including the admin, never see them: the API returns `"tags": []` on links that aren't yours, `GET /api/tags` lists only your own, and `?tag=` only matches your own links.
- They are included in the [data export](account-data.md) and in the **Export CSV** of My Links.

## Click counting

- Bots are redirected but not counted.
- A visitor hitting the same link again within 30 seconds counts once.
- Recording is capped three ways so one busy link, or an attack, can't flood the database: per link per minute (`Clicks:MaxRecordedPerLinkPerMinute`), across the site per minute (`Clicks:MaxRecordedPerMinute`) and across the site per day (`Clicks:MaxRecordedPerDay`). Past a cap, visitors are still redirected, just not counted.
- Click rows older than `Clicks:RetentionDays` (400 by default) are deleted; each link keeps its all-time count.
- A failed click write never stops the redirect.
- Rate limits group IPv6 clients by their /64, so rotating addresses doesn't get around them.
- A deleted link's code stays reserved, so an old short URL or printed QR code can never start pointing somewhere else.

## Rate limits

Making links:
- Single create, edit (`PATCH`) and bulk create share one budget, counted in links: 30 a minute per signed-in user, or per IP for the API key (`RateLimits:CreatePerMinute`). Anonymous visitors get 20 links an hour per IP.
- Single create and edit each cost 1, even when they fail validation. A bulk request of N URLs costs N.
- A bulk request that fails validation (400) or is over the remaining budget (429) costs nothing. The exception is a batch refused by the Safe Browsing check: that check runs after the budget is taken, so the batch still costs N.

Rate limit for reports: `POST /api/reports` allows 10 an hour per client IP (`RateLimits:ReportPerHour`), then returns 429.
