# Your data

Everything Ovi holds about an account can be downloaded, and the account can be deleted. Both work from a signed-in browser session only: an API key or the admin key gets 403. The **Your data** card on the profile page uses them.

## Download

`GET /api/profile/export` returns one JSON file (`ovi-export-YYYY-MM-DD.json`) with:

- the account: name, email, latest sign-in provider, and every sign-in that opens it (`signIns`)
- the names and first characters of your API keys, never a key
- every link (with its click limit, `maxClicks`, and `uses` made under it), deleted ones marked with `deletedAt` and protected ones with `hasPassword` (never the password or its hash), each with its `tags`, and each click's time, referrer, device and browser
- your link-in-bio page and how often each entry was followed

The file is written as it is read, so a large account doesn't have to fit in memory. An account runs one export at a time; a second one gets 429 until the first finishes.

## Delete

`DELETE /api/profile` with `{"confirm": "delete"}` (400 without it) deletes the account and returns 204. It:

- removes the account, its API keys, its link-in-bio page and all click history
- erases where each link pointed its tags and any link password hash, and keeps the short codes as deleted links, so nobody can take over a printed or shared code
- keeps open abuse reports about those links
- signs every device out

Signing in again later starts a new, empty account.
