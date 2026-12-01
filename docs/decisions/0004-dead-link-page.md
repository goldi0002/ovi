# 0004: Show a page, not JSON, when a browser opens a dead short link

- **Status:** accepted
- **Date:** 2026-12-01

## Context

Opening a short link that is unknown, expired or disabled in a browser showed raw problem-details JSON (`{"title":"This link has expired.","status":410}`). People who tapped a dead link or scanned a dead QR code could not tell what happened.

## Decision

- **Content negotiation on the same URL.** `GET /{code}` and `GET /b/{handle}/{id}` answer a browser with the web app's `index.html` and the real status (404, or 410 for expired and disabled). The page reads a `<meta name="ovi-link-state" content="not-found|expired|disabled">` that the server adds to the head from a fixed enum. Nothing from the request is reflected.
- **Who counts as a browser.** `Accept` names `text/html` with a quality above 0 that `application/json` doesn't outrank, and the request has no `X-Ovi-Request` header. `*/*` (curl), the UI's own fetches, other API clients and a UI-less build keep the JSON, unchanged.
- **Headers.** The HTML carries the usual CSP (`script-src 'self'`), nosniff, noindex, `Cache-Control: no-store`; every dead-link response, JSON or HTML, carries `Vary: Accept`.
- **One generic "disabled" page.** A blocked site and a suspended owner look the same, and the page never says why.
- **Not covered.** `/{code}/qr` returns an image and stays JSON.
- **Shared code.** `ServeIndex` and the dead-link page both use `WebUiSetup.RenderIndex`.

## Alternatives considered

- **Redirect to `/link-unavailable?reason=expired`:** loses the 404/410 signal for crawlers and monitors, and anyone can craft the URL.
- **Static server-rendered HTML:** would duplicate the styling and dark-mode tokens outside the React app.

## Consequences

- API behaviour doesn't change; callers who send `Accept: text/html` on purpose get a page.
- `RenderIndex` builds canonical and `og:` URLs from the request host without HTML-escaping (already true before this change); tracked as a separate hardening item.
