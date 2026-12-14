# Bulk create

`POST /api/links/bulk` shortens up to 25 URLs at once for signed-in users and the API key. Anonymous callers get 401 ("Sign in to shorten many links at once."). With a cookie, send `X-Ovi-Request: 1` as for any other change.

```bash
curl -X POST localhost:5080/api/links/bulk -H "X-Api-Key: $KEY" -H 'content-type: application/json' \
  -d '{"urls":["https://example.com/a","https://example.com/b"],"expiresAt":"2030-01-01T00:00:00Z"}'
```

```http
HTTP/1.1 201 Created

{
  "items": [
    { "code": "aB3xK9q", "shortUrl": "http://localhost:5080/aB3xK9q", "qrCodeUrl": "http://localhost:5080/aB3xK9q/qr",
      "url": "https://example.com/a", "clicks": 0, "createdAt": "2026-11-18T10:00:00Z", "lastClickedAt": null,
      "expiresAt": "2030-01-01T00:00:00Z", "tags": [] },
    { "code": "Tz7mQ2w", "shortUrl": "http://localhost:5080/Tz7mQ2w", "qrCodeUrl": "http://localhost:5080/Tz7mQ2w/qr",
      "url": "https://example.com/b", "clicks": 0, "createdAt": "2026-11-18T10:00:00Z", "lastClickedAt": null,
      "expiresAt": "2030-01-01T00:00:00Z", "tags": [] }
  ]
}
```

- Instead of `urls` you can send `items`, each `{ "url": "...", "customCode": "optional", "expiresAt": "optional" }`, to choose a code and an expiry per link. An item's `expiresAt` wins over the top-level one, and an item without `customCode` gets a random code. Send `urls` or `items`, not both. Custom codes follow the single-create rules and must be free (deleted links keep their codes); a bad, repeated or taken code is a 400 keyed `items[i].customCode`, and URL and expiry problems are keyed `items[i].url` and `items[i].expiresAt`. A 400 still creates nothing and costs nothing.
- `items` in the response is in the same order as `urls` (or `items`). The same URL twice gets two links.
- Each URL is checked by the same rules as single create. Leading and trailing spaces are trimmed, but empty items aren't skipped: they're errors.
- It's all or nothing. If any URL or the expiry is invalid, the response is 400, nothing is created, and every problem is listed. URL errors are keyed by zero-based position:

```json
{
  "title": "One or more validation errors occurred.",
  "status": 400,
  "errors": {
    "urls[1]": ["Enter a full web address starting with http:// or https://."],
    "expiresAt": ["The expiry date must be in the future."]
  }
}
```

- A missing or empty `urls` list gives `errors.urls` = `["Add at least one URL."]`. More than 25 gives `["You can shorten at most 25 URLs at once."]` before any URL is checked.
- `customCode` and a per-link `expiresAt` are only read from `items`. With `urls`, every link gets a random code and the request-level `expiresAt`. Sending both `urls` and `items` gives 400 under `items`: `"Send either urls or items, not both."`; an empty or over-long `items` list is reported under `items` instead of `urls`.
