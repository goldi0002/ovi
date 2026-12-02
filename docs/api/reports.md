# Report a link

Anyone can report a short link. No sign-in is needed, but the request must send `X-Ovi-Request: 1`.

```bash
curl -X POST localhost:5080/api/reports -H 'X-Ovi-Request: 1' -H 'content-type: application/json' \
  -d '{"link":"https://getovi.link/abc123","reason":"phishing","details":"Fake bank login page"}'
# 202 Accepted, empty body
```

- `link` is an Ovi code or a short URL on this site's own host. Anything else gets 400 ("Enter an Ovi short link or its code.").
- `reason` is `phishing`, `malware`, `spam` or `other`.
- `details` is optional, trimmed, at most 500 characters. Line breaks (`\n`, `\r\n` or `\r`, all saved as `\n`) and tabs are fine; any other control or direction-override character gets 400 ("The details contain characters that can't be saved."). More than 500 characters after that gives 400 ("Keep the details under 500 characters.").
- Expired and disabled links can be reported. A deleted link gets 404.
- Each link keeps at most 50 open reports. Later ones get 202 but are dropped, so one link can't flood the list.
- A report stores the link, reason, details and time. It never stores the reporter's IP address, user agent or account.

An admin then closes a link's reports from the **Reports** tab, or with `POST /api/admin/reports/{code}/resolve`. Closing marks all of the link's open reports `dismissed` or `actioned`; it doesn't delete or disable the link, so do that separately if needed.
