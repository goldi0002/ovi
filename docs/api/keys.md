# Personal API keys

Signed-in users can make up to five keys on their profile page, to script their own links or to power a CLI, an extension or a bot.

- A key looks like `ovi_` and 32 characters (192 random bits). It is shown once, when it is made. Ovi stores only its SHA-256 hash, so a lost key can't be recovered: make a new one.
- Send it as `X-Api-Key`. It acts as its owner for their own links, and nothing else: no admin routes, no other people's links, no key management.
- Revoking a key, or suspending the account, stops it on the very next request. Every key request looks the key up, so nothing is cached.
- Wrong keys count against `RateLimits:ApiKeyFailuresPerMinute` per client, like the admin key. The create and read limits are the same as for a browser session, except that reads for a key are counted per client address.
- "Last used" is written at most once an hour per key, so it can be up to an hour out of date.
- Signing out ends browser sessions but not keys: revoke a key on the profile page to stop it. A client that sends many wrong keys is blocked for a minute, which also blocks valid keys from the same address for that minute.
