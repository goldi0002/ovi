# API overview

Ovi's HTTP API is what the web app itself uses, so anything you can do in the browser you can script. A public page, `/url-shortener-api`, shows the same calls with curl examples.

For the terminal, the [command-line tool](../cli.md) wraps the common calls.

## Who is calling

Each `/api` request acts as one of four callers:
- **Admin:** sends the server's `X-Api-Key` (`Auth__ApiKey`). A wrong key is always a 401, with no fallback to the cookie. The admin sees every link.
- **User with a personal key:** sends their own key, which looks like `ovi_…`, in `X-Api-Key`. It acts as that user, for their own links only, with no `X-Ovi-Request` header needed. It is never an admin, even when its owner is, and it can't make or revoke keys. See [Personal API keys](keys.md#personal-api-keys).
- **User:** has the session cookie from signing in, and sees only their own links.
- **Anonymous:** neither. Can only create links one at a time, with no custom code, and they expire within 30 days.

Redirects and QR codes are public.

## Errors

Errors use RFC 7807 problem JSON:
- 400: validation failed.
- 401: the API key is wrong, or the endpoint needs you to sign in.
- 403: a cookie request that changes data is missing `X-Ovi-Request`, or the account is suspended.
- 409: the code is already taken.
- 413: the request body is over 64 KB.
- 429: the client is over its rate limit. Link creation, edits and deletes also send a `Retry-After` header (in seconds).
- 503: no free random code could be found. Nothing was created, so it's safe to retry.

## Example

```bash
KEY=dev-key-change-me
curl -X POST localhost:5080/api/links -H "X-Api-Key: $KEY" -H 'content-type: application/json' \
  -d '{"url":"https://learn.microsoft.com/dotnet","customCode":"dotnet","expiresAt":"2030-01-01T00:00:00Z"}'
curl -i localhost:5080/dotnet
curl -o dotnet.png localhost:5080/dotnet/qr
```
