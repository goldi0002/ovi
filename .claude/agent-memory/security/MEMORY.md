# security memory

- Create rate limit (Security/RateLimits.cs): fixed window, 1 permit per request; user 30/min, anon 20/h per IP, API key keyed by IP. Any multi-item endpoint must consume one permit per item from the same partition.
- Global Kestrel body limit 64 KB (Program.cs). Raise per endpoint only.
- CSRF: CallerFilter on the /api/links group enforces X-Ovi-Request for cookie callers on non-GET. New routes must sit in that group.
- URL checks: LinkRules.UrlProblem (userinfo, self, blocked host, unsafe chars, store AbsoluteUri). Never copy.
- Since bulk (ADR 0002): create/PATCH limits are CreateBudget (Security/CreateBudget.cs), an endpoint filter after CallerFilter, counted per link. The middleware "create" policy is gone. Bulk = POST /api/links/bulk, signed-in or API key, max min(25, CreatePerMinute), all or nothing.
- UrlProblem now stores punycode hosts (WithAsciiHost keeps userinfo/port/query, so later checks still see them); redirect uses LinkRules.RedirectTarget for legacy Unicode rows.
- Known open (lead has draft issue): DELETE /api/links/{code} has no rate limit.
- Click limits (#68): ClickLimit.GateAsync does a conditional UPDATE on every redirect, never using the cache, and returns 503 on database failure. Bots (ClientInfo.BotPattern, incl. ^WhatsApp/ previews) and prefetch/prerender requests get 403 and use nothing; the limited redirect is Cache-Control: no-store. Email scanners with browser UAs can still use a click (documented; not fixable by UA).
- RedirectCache (since #68): a global generation counter goes up on every Remove/Clear. Never call Remove on a path that anonymous users can trigger cheaply (e.g. a 404 for an unknown code), or they can keep the cache from storing anything.
