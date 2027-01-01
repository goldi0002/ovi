# Rules and limits

## Validation

- URLs are trimmed, then must be absolute `http` or `https` with a host and no spaces, at most 2048 characters (also after encoding).
- The stored URL is the ASCII form: punycode host, percent-encoded path, so it is always safe to send in a `Location` header. Control characters and bidi overrides are refused.
- A URL can't contain a user name or password (`https://bank.example@evil.example` is a phishing trick).
- A URL can't point back at the shortener, or at a site in `Links:BlockedHosts` or one an admin [blocked from the dashboard](../admins.md#blocked-sites).
- A URL can't point at this machine or a private network: loopback, private, link-local (including the cloud metadata address `169.254.169.254`), carrier-grade NAT, multicast and reserved IP addresses, in any spelling (`http://3232235777/` is `192.168.1.1`), names with no dot (`http://intranet/`) and names ending in `localhost`, `.local`, `.internal`, `.lan` or `.home.arpa`. A short link to one of these makes the visitor's browser call their own router, dev server or cloud metadata service. A server used only on a private network can allow them with `Links:AllowPrivateHosts`. Like Safe Browsing, this is checked when a link is made or changed, so existing links keep working.
- When `SafeBrowsing:ApiKey` is set, a URL that Google Safe Browsing flags as unsafe is refused with 400 under `url` (see [Abuse protection](../abuse-protection.md)).
- A custom code is 3 to 32 characters of letters, digits, `-` or `_`, and only for signed-in users and the admin. It can't be a reserved word (`api`, `auth`, `swagger`, `openapi`, `health`, `qr`, `assets`, `links`, `admin`, `report`, `profile`, `privacy`, `terms`, `qr-code-generator`, `self-host`, `utm-link-builder`, `bitly-alternative`, `url-shortener-api`, `bulk-url-shortener`). Each page of the web app is reserved, so a short link can never hide one.
- `expiresAt` must be in the future and at most 10 years away. Anonymous links expire after 30 days by default, and can't be set to last longer.
- `maxClicks` is a whole number from 1 to 1,000,000, and only for signed-in users, personal keys and the admin, like a custom code. See [Click-limited links](#click-limited-links).
- Request bodies over 64 KB are refused.
- Tags: see [Tags](#tags) below.
- Hosts are compared in one normal form (punycode, lowercase, no trailing dot), so `Evil.COM.` matches a block on `evil.com`. The blocklist also applies when a link is visited: links made before a site was blocked return 410. A link or link-in-bio entry is only ever redirected to an `http` or `https` address: if a stored URL is anything else (which the API never stores, but a row changed in the database directly could hold), the visit returns 410 like a disabled link, and so does its QR code.

## Tags

Signed-in users can label their own links with tags and filter **My Links** by one.

- A link has at most 10 tags. Each is 1 to 32 characters of letters `a`-`z`, digits, `-` or `_`, with no spaces. Other characters (accented or non-Latin letters, emoji, commas) are refused with 400 under `tags`, so two tags that look alike are always the same tag.
- Tags are trimmed and lowercased, repeats are dropped, and they are stored sorted: `[" Work", "launch", "WORK"]` is stored as `["launch", "work"]`. The limit of 10 counts tags after that.
- Tags belong to the link's owner. Only callers with an account (a browser session or a personal API key) can set them; links made anonymously or with the admin API key have none. Other people, including the admin, never see them: the API returns `"tags": []` on links that aren't yours, `GET /api/tags` lists only your own, and `?tag=` only matches your own links.
- They are included in the [data export](account-data.md) and in the **Export CSV** of My Links.

## Password-protected links

- A signed-in user (or a personal or admin API key) can give a link a password when making it (`password` on `POST /api/links`) or later (`password` or `clearPassword` on `PATCH /api/links/{code}`). Links made without signing in can't have one, since nobody could manage it: 400 "Sign in to protect a link with a password."
- A password is 6 to 128 characters, used exactly as typed (no trimming; case matters), without control characters.
- Only a hash is stored: PBKDF2 with HMAC-SHA512, a random salt per password and 100,000 iterations (ASP.NET Core's `PasswordHasher`). No API returns the password or its hash; links carry only `hasPassword`. The data export does the same, and deleting the account erases the hash.
- Opening the short link shows a small password form instead of redirecting (401, not indexed, not cached, no script). The right password redirects (303); every visit asks again, since nothing is remembered in a cookie.
- **Tries are limited**, counted before the password is checked so parallel requests can't slip past:
  - per client, every try, right or wrong: 10 a minute (`RateLimits:LinkPasswordTriesPerMinute`), on all protected links together. Checking a password is slow on purpose, so this also bounds the work one client can cause;
  - per link, wrong passwords only: 30 a minute from anyone (`RateLimits:LinkPasswordFailuresPerLinkPerMinute`). This stops a guesser spread over many addresses. While a link is over it, a client that hasn't guessed wrong on that link this minute still gets one try a minute, so real visitors aren't shut out for as long as an attacker keeps going (which they otherwise could). These grace tries are capped per link at the same 30 a minute, so many addresses can't use them to lift the link's limit (a grace try with the right password gives its slot back);
  - over a limit, every try gets 429 with `Retry-After` until the minute is over, a right password included;
  - at most `RateLimits:LinkPasswordConcurrentChecks` passwords (the number of CPUs by default) are checked at once on the server; past that a try gets 503 and costs nothing.
  The counters are in memory, per server. If a counter table fills up within one minute, new clients are refused for the rest of that minute rather than anyone's count being reset.
- **Only from Ovi's own page.** A browser post from another site (`Sec-Fetch-Site` other than `same-origin`, or an `Origin` that isn't this server's address or `App:PublicBaseUrl`) gets 403, so another site can't spend its visitors' tries or count clicks with a made-up referrer. Clients that send neither header, such as curl, are allowed.
- **Stats** count only visitors who got through: showing the form, and wrong passwords, count nothing. The referring site is carried through the form, so it is the site the visitor came from, not Ovi.
- **The QR code** points at the short link as usual, so scanning it shows the form.
- **With a click limit.** A link can have both a password and a [click limit](#click-limited-links). Only the right password uses one: showing the form, wrong passwords and tries turned away with 429 or 503 use nothing. The right password from a bot or a browser prefetch gets 403 and uses nothing, as on the redirect. Once the uses are gone, opening the link shows the "expired" page (410) instead of the form, and the right password gets 410 too. The redirect after the right password is never cached.
- **Bulk create** can't set passwords: a request with `password` gets 400 rather than making unprotected links.
- **Link in bio** can't list a short link at all (entries can't point back at Ovi), so a protected link can't be put on a bio page and the password can't be skipped that way.
- **The command-line tool** doesn't set passwords, since a password typed on a command line ends up in shell history and the process list. Use the web app or `PATCH /api/links/{code}` with a personal API key. `ovi list` and `ovi shorten` are unchanged.
- **The redirect cache** keeps the hash with the link, so a cached protected link still asks for the password, and setting a password clears the cache at once on that server. With several servers, another server may keep redirecting a link that just got a password for up to `Links:RedirectCacheSeconds` (15 seconds by default), as for any edit, and while the database is unreachable a stale cached entry from before the password was set can be served for up to an hour.

## Click counting

- Bots are redirected but not counted.
- A visitor hitting the same link again within 30 seconds counts once.
- Recording is capped three ways so one busy link, or an attack, can't flood the database: per link per minute (`Clicks:MaxRecordedPerLinkPerMinute`), across the site per minute (`Clicks:MaxRecordedPerMinute`) and across the site per day (`Clicks:MaxRecordedPerDay`). Past a cap, visitors are still redirected, just not counted.
- Click rows older than `Clicks:RetentionDays` (400 by default) are deleted; each link keeps its all-time count.
- A failed click write never stops the redirect.
- Rate limits group IPv6 clients by their /64, so rotating addresses doesn't get around them.
- A deleted link's code stays reserved, so an old short URL or printed QR code can never start pointing somewhere else.

## Click-limited links

A link made or edited with `maxClicks` stops working after that many uses; `maxClicks: 1` is a one-time link. Once used up it behaves like an expired link: `/{code}` and `/{code}/qr` return 410 ("This link has reached its click limit."), a browser gets the same "expired" page, and the Links page lists it under **Expired** with a **Used up** badge.

- **What uses one.** Every redirect to a person, whether or not the click is recorded in the stats. A visitor opening it twice within 30 seconds uses two (the stats count one), and so do visits past the click-recording caps, because each redirect reveals the destination.
- **Bots and link previews.** A `HEAD` request, or one whose User-Agent looks like a bot (the same test that keeps bots out of the stats: Slack, iMessage, WhatsApp (a User-Agent starting `WhatsApp/`; WhatsApp's in-app browser is not a bot), Facebook, Discord and Telegram previews, search crawlers, `curl`, `wget`, Python and similar) gets 403 and uses nothing, and is never shown the destination. If previews were redirected, pasting a one-time link into a chat would use it up before the recipient clicked; if they were redirected without using one, anyone could skip the limit by sending a bot's User-Agent. The cost is that a script with such a User-Agent can't open a click-limited link; give it a link without a limit. Links without a limit still redirect bots as before. Browser prefetches and prerenders (a `Sec-Purpose` or `Purpose` header saying `prefetch`) are refused the same way and use nothing; the browser loads the link for real when the person opens it.
- **Email.** Email security scanners (Microsoft Defender Safe Links, Proofpoint, Mimecast and others) open every link in a message, with an ordinary browser User-Agent, before the recipient sees it. They can't be told apart from a person, so they use a click, and a one-time link sent by email can be used up before the recipient opens it. For email, set a limit of 2 or 3, or send a one-time link by chat instead.
- **No caching.** The redirect from a click-limited link is sent with `Cache-Control: no-store`, so no browser or proxy cache can replay it without a use.
- **No double use.** A use is taken with one conditional database update (`Uses = Uses + 1 WHERE Uses < MaxClicks`), so concurrent visits, on one server or several, never get more redirects than the limit. The check always reads the database, never the [redirect cache](../configuration.md), and fails closed: if the database can't be reached the visitor gets 503 and normally nothing is used, instead of the cached redirect that other links fall back to.
- **QR codes and previews of the link itself.** Fetching `/{code}/qr` never uses one; it returns 410 once the link is used up. A link-in-bio entry is not a short link, so it has no click limit.
- **Editing.** A new `maxClicks` keeps the uses already made: raise it to allow more, or lower it to the number already made to stop the link at once. `clearMaxClicks: true` removes the limit and resets the count, so a limit added later counts from zero. Links without a limit don't count uses. The use count is separate from the click stats, so the 30-second dedupe and the recording caps never give a use back.
- **Expiry.** A link can have both an expiry and a click limit; it stops at whichever comes first.

- **Passwords.** A link can have both a password and a click limit: a use is taken only when someone enters the right password, never for showing the password form or for a wrong one. See [Password-protected links](#password-protected-links).

## Rate limits

Making links:
- Single create, edit (`PATCH`) and bulk create share one budget, counted in links: 30 a minute per signed-in user, or per IP for the API key (`RateLimits:CreatePerMinute`). Anonymous visitors get 20 links an hour per IP.
- Single create and edit each cost 1, even when they fail validation. A bulk request of N URLs costs N.
- A bulk request that fails validation (400) or is over the remaining budget (429) costs nothing. The exception is a batch refused by the Safe Browsing check: that check runs after the budget is taken, so the batch still costs N.

Guessing link passwords: see [Password-protected links](#password-protected-links).

Rate limit for reports: `POST /api/reports` allows 10 an hour per client IP (`RateLimits:ReportPerHour`), then returns 429.
