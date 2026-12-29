# Configuration

| Setting | Env var | Default | Notes |
|---|---|---|---|
| `Auth:ApiKey` | `Auth__ApiKey` | none (`dev-key-change-me` in Development) | The admin key: full access to every link. If unset, admin access is off. |
| `Auth:Google:ClientId` / `ClientSecret` | `Auth__Google__ClientId` / `Auth__Google__ClientSecret` | none | Turns on **Continue with Google** |
| `Auth:GitHub:ClientId` / `ClientSecret` | `Auth__GitHub__ClientId` / `Auth__GitHub__ClientSecret` | none | Turns on **Continue with GitHub** |
| `Auth:AdminEmails` | `Auth__AdminEmails` | none | Comma-separated verified emails that are admins when signed in (case-insensitive) |
| `Links:BlockedHosts` | `Links__BlockedHosts` | none | Comma-separated sites that can't be shortened (their subdomains too), e.g. to stop spam. Admins can also block sites from the dashboard without a restart: see [Blocked sites](admins.md#blocked-sites) |
| `Links:AllowPrivateHosts` | `Links__AllowPrivateHosts` | `false` | Allows new links to localhost and private network addresses (`192.168.x.x`, `10.x.x.x`, `http://intranet/`, `.local` and so on). Leave it off on a public server; turn it on only when the server and everyone using it are on the same private network. Links made before you turn it off keep working |
| `Links:BlockedSitesRefreshSeconds` | `Links__BlockedSitesRefreshSeconds` | `30` | How often a server re-reads the sites admins blocked from the dashboard, so a change made on another server arrives. A change made on this server applies at once. Minimum `1` |
| `SafeBrowsing:ApiKey` | `SafeBrowsing__ApiKey` | none | Google Safe Browsing API key. When it's missing or blank, the check is off. See [Abuse protection](abuse-protection.md#abuse-protection) |
| `SafeBrowsing:TimeoutSeconds` | `SafeBrowsing__TimeoutSeconds` | `3` | How long to wait for Google before allowing the link. Minimum `1`; a value that isn't a whole number falls back to `3` |
| `App:PublicBaseUrl` | `App__PublicBaseUrl` | none (`RENDER_EXTERNAL_URL` on Render) | **Set in production.** Base for short URLs and QR codes. If neither is set, they're built from the request's Host header, which clients control. |
| `App:TwitterHandle` | `App__TwitterHandle` | none | The site's account on X, such as `@getovi`. Share cards name it as the site's account; left out when it isn't set or isn't a valid handle |
| — | `DATABASE_URL` | none | **Required in production.** Postgres URL or Npgsql connection string for app traffic (Neon: pooled endpoint) |
| — | `DATABASE_URL_UNPOOLED` | `DATABASE_URL` | Connection used to run migrations (Neon: direct endpoint) |
| `ConnectionStrings:Default` | `ConnectionStrings__Default` | none (local Postgres in Development) | Fallback when `DATABASE_URL` isn't set |
| `RateLimits:CreatePerMinute` | `RateLimits__CreatePerMinute` | `30` | Links made or edited per minute per signed-in user (and per IP for the API key). A bulk request of N URLs counts as N. It also caps the bulk batch size: below `25`, a bulk request can hold at most this many URLs, and a larger one gets 400 |
| `RateLimits:AnonymousCreatePerHour` | `RateLimits__AnonymousCreatePerHour` | `20` | Links made per IP without signing in |
| `RateLimits:AuthPerMinute` | `RateLimits__AuthPerMinute` | `20` | Sign-in starts per IP |
| `RateLimits:StatsPerMinute` | `RateLimits__StatsPerMinute` | `60` | Stats requests per user (or per IP) |
| `RateLimits:ReadsPerMinute` | `RateLimits__ReadsPerMinute` | `120` | Link list, link lookup and session requests per user (or per IP) |
| `RateLimits:HealthPerMinute` | `RateLimits__HealthPerMinute` | `30` | `/health` (the database check) requests per IP; `/health/live` is not limited |
| `RateLimits:ReportPerHour` | `RateLimits__ReportPerHour` | `10` | Reports sent per client IP per hour |
| `RateLimits:ApiKeyFailuresPerMinute` | `RateLimits__ApiKeyFailuresPerMinute` | `10` | Wrong `X-Api-Key` attempts per client per minute before 429, so a key can't be guessed online |
| `RateLimits:LinkPasswordTriesPerMinute` | `RateLimits__LinkPasswordTriesPerMinute` | `10` | Password tries on [protected links](api/rules.md#password-protected-links) per client per minute, right or wrong (each check costs CPU), before 429 |
| `RateLimits:LinkPasswordFailuresPerLinkPerMinute` | `RateLimits__LinkPasswordFailuresPerLinkPerMinute` | `30` | Wrong passwords on one protected link per minute, from any client, before 429; stops guessing spread over many addresses. While a link is over it, a client with no wrong password on that link this minute still gets one try a minute, up to this many such tries per link |
| `RateLimits:LinkPasswordConcurrentChecks` | `RateLimits__LinkPasswordConcurrentChecks` | number of CPUs | Link passwords checked at the same time on the whole server; past that a try gets 503 with `Retry-After: 1` instead of queueing, so password checks can't starve other requests |
| `Clicks:DedupeSeconds` | `Clicks__DedupeSeconds` | `30` | Repeat visits from the same client to the same link within this window count once |
| `Clicks:MaxRecordedPerMinute` | `Clicks__MaxRecordedPerMinute` | `1000` | Clicks recorded per minute across the whole site; beyond it, visitors are still redirected but not counted |
| `Links:ReservedBioHandles` | `Links__ReservedBioHandles` | none | Comma-separated extra [link-in-bio](api/bio.md) handles nobody can take (case-insensitive), on top of the built-in list of names that could pass for Ovi or a well-known service |
| `Links:RedirectCacheSeconds` | `Links__RedirectCacheSeconds` | `15` | How long a followed link is remembered in memory before the database is asked again. Edits, deletes and suspensions clear it at once; if the database is unreachable, a remembered link keeps working for up to an hour. A [click-limited link](api/rules.md#click-limited-links) still uses its limit in the database on every visit, so the cache never serves one past its limit. `0` turns it off |
| `Clicks:MaxRecordedPerLinkPerMinute` | `Clicks__MaxRecordedPerLinkPerMinute` | `60` | Clicks recorded per link per minute, so one busy or attacked link can't use up the site's budget; `0` turns it off |
| `Clicks:MaxRecordedPerDay` | `Clicks__MaxRecordedPerDay` | `50000` | Clicks recorded per day across the whole site, which bounds how fast the Clicks table grows; `0` turns it off |
| `Clicks:RetentionDays` | `Clicks__RetentionDays` | `400` | Click rows older than this are deleted every 6 hours (never below 366, so stats stay complete); `0` keeps them forever. All-time counts are kept on each link |
| `RateLimits:RedirectPerMinute` | `RateLimits__RedirectPerMinute` | `300` | Per client IP, covers redirects and QR codes |
| `ReverseProxy:KnownProxies` | `ReverseProxy__KnownProxies__0` | none | IPs of your reverse proxy / load balancer. Needed so rate limits see real client IPs |
| `ReverseProxy:KnownNetworks` | `ReverseProxy__KnownNetworks__0` | none | Same, as CIDR ranges (e.g. `10.0.0.0/8`) |
| `ReverseProxy:TrustAllProxies` | `ReverseProxy__TrustAllProxies` | `false` | Trust forwarded headers from any sender. Only for platforms where the app is reachable solely through the platform's proxy (Render). |
| `ReverseProxy:ForwardLimit` | `ReverseProxy__ForwardLimit` | `1` | How many proxies deep to read `X-Forwarded-*` headers. Raise it only when several trusted proxies are chained |
| `ReverseProxy:ClientIpHeader` | `ReverseProxy__ClientIpHeader` | `X-Forwarded-For` | Header holding the client IP, if the platform uses a different one |
| `KeepAlive:Enabled` | `KeepAlive__Enabled` | `false` | Ping the app's own public URL on a timer so sleeping hosts (Render free) keep it awake |
| `KeepAlive:IntervalMinutes` | `KeepAlive__IntervalMinutes` | `10` | Time between pings; keep it under the host's idle timeout |
| `KeepAlive:Url` | `KeepAlive__Url` | public base URL + `/health/live` | URL to ping. It must go through the host's proxy, so not `localhost` |
| `Swagger:Enabled` | `Swagger__Enabled` | `true` in Development, else `false` | Serves `/openapi/v1.json` and `/swagger` |
| `DataProtection:CertificatePath` | `DataProtection__CertificatePath` | none | PFX file whose certificate encrypts the sign-in key ring stored in the database. **Set in production** |
| `DataProtection:CertificatePassword` | `DataProtection__CertificatePassword` | none | Password for that PFX file |

In production `Auth:ApiKey` must be at least 32 characters and can't be the development key (`dev-key-change-me`); the app refuses to start otherwise. `appsettings.Development.json` is left out of published images.

## Encrypting the sign-in key ring

The keys that encrypt session cookies live in the `DataProtectionKeys` table, so whoever can read the database could forge a session. Encrypt them with a certificate kept outside the database, e.g. a Render secret file:

```bash
openssl req -x509 -newkey rsa:2048 -nodes -days 3650 -keyout dp-key.pem -out dp-cert.pem -subj "/CN=ovi-dataprotection"
openssl pkcs12 -export -out dp.pfx -inkey dp-key.pem -in dp-cert.pem -passout pass:"$DP_PASSWORD"
```

Set `DataProtection__CertificatePath` to the PFX file's path and `DataProtection__CertificatePassword` to its password. Keep the file for the life of the deployment: the stored keys are encrypted with it, and replacing it makes them unreadable, so everyone signs in again.

## Deploying behind a reverse proxy

Terminate TLS at the proxy (nginx, Caddy, a cloud load balancer and so on). Set `ReverseProxy:KnownProxies` or `KnownNetworks` to the proxy's address.

`X-Forwarded-For`, `X-Forwarded-Proto` and `X-Forwarded-Host` are only trusted from those addresses. If you skip this, every client shares the proxy's rate limit. HSTS is sent outside Development.

The app keeps no local state, so you can run several instances against the same database.
