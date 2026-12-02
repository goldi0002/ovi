# Abuse protection

Ovi can check destination URLs against [Google Safe Browsing](https://developers.google.com/safe-browsing) before it shortens them. It's off until you set `SafeBrowsing__ApiKey`.

What it does:
- It checks a new link (`POST /api/links`), a bulk request (`POST /api/links/bulk`) and an edit (`PATCH /api/links/{code}`) when the edit changes the URL.
- It looks for malware, social engineering (phishing), unwanted software and potentially harmful applications.
- It runs after the normal URL rules and after the create rate limit, so it isn't a free lookup service.
- A flagged URL gets 400 with `"This site is flagged as unsafe by Google Safe Browsing, so it can't be shortened."` under `url` (bulk: `urls[i]` or `items[i].url`).
- A bulk request is one request to Google. If any line is flagged, every flagged line is listed and nothing is created.
- Links that already exist are not checked again.

If Google can't answer, Ovi allows the link (it fails open), so a Google outage doesn't stop shortening:
- A timeout, network error, bad answer or other error status logs a warning.
- Google answering 429 (quota used up) or 403 (key refused) logs an error, and the link is still allowed. Watch for these in your logs.
- This means unsafe links can be made while Google is down or your quota is used up.

To get a key:
1. In the [Google Cloud Console](https://console.cloud.google.com), create or pick a project and enable the **Safe Browsing API**.
2. Under **APIs & Services → Credentials**, create an API key and restrict it to the Safe Browsing API.
3. Set it as `SafeBrowsing__ApiKey` (on Render, in the service's **Environment** tab).

Notes:
- Ovi sends the key as the `key` query parameter, which is how the Lookup API takes it. The HTTP client's request logging is removed and Ovi's own log lines never include the URL, so the key isn't logged.
- Google's Safe Browsing API terms allow non-commercial use only. For commercial use, Google offers the Web Risk API, which Ovi doesn't use.
