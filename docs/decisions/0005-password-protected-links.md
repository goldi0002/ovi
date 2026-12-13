# 0005: Password-protected links use a server-rendered form

- **Status:** accepted
- **Date:** 2026-12-13
- **Issue:** #67

## Context

Self-hosters share links that should only open for people who know a password. A protected link must never redirect without the password (not from the redirect cache, a QR code, link in bio or bulk create), the password must not leak through the API, and guessing it online must be impractical. The page that asks for it has to work under the CSP (`script-src 'self'`, no inline scripts) and stay out of search indexes.

## Decision

- **Storage.** A nullable `Links.PasswordHash` column (migration `AddLinkPassword`), filled by ASP.NET Core's `PasswordHasher` (PBKDF2, HMAC-SHA512, 100,000 iterations, random salt). APIs and the data export only say `hasPassword`. Rules (6 to 128 characters, no control characters, signed-in callers only) live in `LinkRules.PasswordProblem`.
- **One gate on the redirect path.** `GET /{code}` checks `PasswordHash` after the not-found, expired and disabled checks and before any click is recorded. The cached `Link` carries the hash, so a cached entry can't skip the gate, and an edit clears the cache as before.
- **A plain HTML form, rendered by the server.** For a browser, `GET /{code}` answers 401 with a small page holding `<form method="post" action="/{code}">`; other clients get a 401 problem. It has no script at all, its own CSP (`default-src 'none'; style-src 'self'; frame-ancestors 'none'; base-uri 'none'`), `noindex` (header and meta), `Cache-Control: no-store`, and a stylesheet at `/link-password.css` that uses only system colours with `color-scheme: light dark`. It works without JavaScript and without the web UI being built.
- **Unlocking.** `POST /{code}` reads the form, always from the database (never the cache), applies the same dead-link checks, then the throttle, then the password, and answers 303 to the destination. The click is counted only then. Nothing is remembered: no cookie, so every visit asks again.
- **Brute force.** `LinkPasswordThrottle` counts wrong passwords per client (10 a minute) and per link (30 a minute, from anyone). Once either is used up, tries are refused with 429 before the password is checked, a right one included. The per-route redirect limit (300 a minute per client) still applies, and also bounds the PBKDF2 work an attacker can cause.
- **CSRF and `X-Ovi-Request`.** The unlock post is not part of the JSON API and doesn't go through `CallerFilter`: it reads no session cookie and acts as no account, so the `X-Ovi-Request` rule (which proves a cookie-authenticated change came from Ovi's UI) doesn't apply and is unchanged everywhere it does. A cross-site post to it can only do what the attacker could do directly: try a password (which spends the attacker's own budgets and the link's) or, with the right password, send the victim's browser to the destination, which the attacker could link to anyway. There is no session to fix and no state to change, so no anti-forgery token is used. Setting, changing and removing a password are `POST`/`PATCH /api/links` calls and keep the header check.
- **`form-action` is left out of the page's CSP.** Browsers apply `form-action` to the redirect that follows a form post, and the destination can be any site, so `form-action 'self'` would block every unlock. The page loads no script and reflects nothing unencoded, so the directive adds little there. The web app's own CSP is unchanged.
- **Referrer.** After the post the browser's `Referer` is Ovi itself, so the form carries the referring site's name (already reduced to a host, as stats store it) in a hidden field. It is no less trustworthy than the `Referer` header it replaces.
- **Elsewhere.** The QR code is unchanged (it points at the short link, so scanning shows the form). Bulk create refuses a `password` with 400 rather than ignoring it. Link in bio can't hold short links at all. The CLI gets no password option (shell history); a personal API key can set one with `PATCH`.

## Alternatives considered

- **Render the form inside the React app (as the dead-link page does, decision 0004).** It would share the app's styling, but needs JavaScript and the built UI, and a fetch-based unlock would need the JSON API's CSRF header. A native form is simpler and works everywhere.
- **Remember an unlocked link in a cookie.** Saves retyping, but adds a credential to protect and expire, and a cookie the privacy page would have to explain. Not worth it for occasional shared links.
- **Only a per-client limit.** Cheaper for visitors, but a guesser with many addresses (or an IPv6 range bigger than a /64) could keep going. The per-link limit trades a short, local lockout for that protection.

## Consequences

- One more public route (`POST /{code}`) and one more stylesheet route. Codes never contain a dot, so the stylesheet can't shadow a link.
- A distributed attack can keep a protected link's real visitors out for up to a minute at a time.
- With several servers, the throttles and the redirect cache are per server, as they already are for API keys and edits.
