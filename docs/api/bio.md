# Link in bio

A signed-in user can publish one page of up to 20 links, shown at `/b/{handle}`: the kind of page you put in a social profile. Visitors see a title, a description and one button per link, each with the destination's site name.

## How it behaves

- **One page per account.** The handle is 3 to 32 letters, digits, `-` or `_`, kept lowercase, and unique across the site. The title is 1 to 60 characters, the description up to 200 and each label 1 to 80.
- **Reserved handles.** Words that would pass for Ovi or a well-known service on a trusted domain (`ovi`, `official`, `support`, `paypal`, `google`, `bank` and similar) are refused, and so is any [reserved code](rules.md). An operator can add more with `Links:ReservedBioHandles` (comma-separated, see [Configuration](../configuration.md)).
- **Destinations follow the rules for short links.** Only valid web addresses, no embedded passwords, nothing that points back at Ovi, the `Links:BlockedHosts` list, and [Google Safe Browsing](../abuse-protection.md) when it is on. A blocked destination returns 410 when followed, and a page whose owner is suspended returns 404.
- **No short links.** An entry can't point at an Ovi short link, so a [password-protected link](rules.md#password-protected-links) can't be put on a page to skip its password.
- **Visitors never see a destination.** The page lists each link's site, and every button goes through `/b/{handle}/{id}`, which counts the click and redirects (302).
- **Clicks are counted like short links.** Bots and repeat clicks within 30 seconds (`Clicks:DedupeSeconds`) are skipped. Changing where an entry points restarts its count; an entry sent with its `id` and the same address keeps it.
- **Cost.** Saving a page costs one permit from the create budget, plus one for each further new or changed destination, because each is looked up like a new link.
- **Search engines.** The page is marked `noindex` and isn't in the sitemap.
- **Share card.** Posted on X, WhatsApp or another app, the page shows its own title and description, with Ovi's share image. The title, description and links are also in the HTML for readers without JavaScript.
- **Browser session only.** Managing the page from an API key gets 403. It is included in [your data export](account-data.md) and deleted with the account.

## Calls

| Method | Path | Auth | Description |
|---|---|---|---|
| `GET` | `/api/bio` | session | Your page: handle, public address, title, description and each entry's label, destination and clicks. 404 if you have none |
| `PUT` | `/api/bio` | session | Make or replace your page (below) |
| `DELETE` | `/api/bio` | session | Delete your page. 204, or 404 if you have none |
| `GET` | `/api/bio/{handle}` | none | What visitors see: title, description and each entry's label, id and site. 404 if there is no page or its owner is suspended |
| `GET` | `/b/{handle}/{id}` | none | Follow an entry: counts the click and redirects. 404 for an unknown entry, 410 if its site was blocked |

```bash
curl -X PUT https://your.domain/api/bio -b cookies.txt \
  -H 'X-Ovi-Request: 1' -H 'content-type: application/json' \
  -d '{
    "handle": "ada",
    "title": "Ada Lovelace",
    "description": "Notes, talks and code.",
    "entries": [
      { "label": "Blog", "url": "https://example.com/blog" },
      { "id": 12, "label": "Talks", "url": "https://example.com/talks" }
    ]
  }'
```

An entry with an `id` is an update of that entry; one without is new; an entry you leave out is removed. Problems come back as a 400 keyed by field (`handle`, `title`, `description`, `entries`, `entries[i].label`, `entries[i].url`). A taken handle gets 409, and so does saving a page that was changed in another window.
