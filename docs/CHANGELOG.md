# Changelog

User-facing changes to Ovi, newest first.

## Unreleased

- **Admin search on phones.** On the admin dashboard's Users and Links tabs, the search box shrank to the width of its magnifier icon on a phone, the Search button hung off the edge of the screen and the page scrolled sideways. The search now takes its own full-width line on a phone and sits beside the heading from tablet width up. Browser only; no API or database change.
- **A command-line tool, `ovi`.** One self-contained program (Linux, macOS, Windows) that shortens links on getovi.link or your own server with a personal API key: `ovi login` (the key is read without echo, checked, then saved owner-only), `ovi shorten` (one URL, several or `-` for standard input, with `--code`, `--expires 30d`, `--copy` and `--json`), `ovi list` and `ovi delete`. Settings come from `--server`, `OVI_URL` and `OVI_API_KEY`, or the saved file; there is deliberately no key option. It never follows redirects with your key, accepts only `https://` servers (plus localhost), and has stable exit codes for scripts. It uses the existing API, so the server is unchanged. Release downloads come in a later change; for now build it with `dotnet publish cli/Ovi.Cli`. See [Command-line tool](cli.md).
- **Documentation site.** The documentation now has its own website, https://goldi0002.github.io/ovi/, built with MkDocs from the Markdown in `docs/` and published from `main`. The README is a short front door that links to it. The site covers self-hosting, every setting, the web app, the whole HTTP API (new pages for link in bio and for downloading or deleting your data), development, testing and releases, with search and light and dark mode, and it doesn't load web fonts from Google. Pages that had drifted from the code were brought up to date: the reserved short codes (`profile`, `utm-link-builder`, `bitly-alternative` and `url-shortener-api` were missing), the sitemap pages, the `Links:ReservedBioHandles` setting, the sign-in route (`/auth/login/{provider}`), the settings for each `.env` value, and the profile, link-in-bio, edit and bulk-action features in the user guide. `/llms.txt` now lists `/privacy` and `/terms`. To keep it from drifting again, CI fails when a setting, reserved code or sitemap page is missing from the docs (`scripts/check-docs.py`) or when a route the app serves isn't in the endpoint reference (a test). No change to the app itself.
- **Sign-in is tested end to end.** New tests run the real Google and GitHub handshake against a fake provider, covering the primary verified email from GitHub, Google's `email_verified` flag, cancelled sign-ins and suspended accounts, so an unverified email can't make an admin. The flood guards for wrong API keys and click recording are tested at their limits too. No change to the app itself.
- **The home page now says what Ovi is to crawlers and answer engines.** Grok, asked about Ovi, called it hosted-only, closed-source and click-tracking, because the page text a crawler reads (the meta, share-card and no-JavaScript descriptions) only mentioned short links, QR codes and stats. They now say Ovi is free and open source (AGPL-3.0), stores no IP addresses and can be run with Docker; the no-JavaScript text links to the self-host guide, the source, the QR generator, the UTM builder, the Bitly comparison and the API guide; and the structured data adds link-in-bio and API keys to the feature list and a "Can I run Ovi myself?" question. The public copy still avoids naming the technology stack. No visible change in the app.
- **Phone layout fixes.** On a phone, a long link, name or label could stretch a page wider than the screen: the profile page (with a long link on the link-in-bio card), the analytics page (a long referrer name) and a public link-in-bio page all scrolled sideways, with the header cut off. A grid without a column template now shrinks to the screen instead of growing to its widest content, which fixes every page at once and keeps new ones from doing it. I checked 15 pages at 320, 360, 390, 768 and 1280 pixels wide with long names, links and labels, and none overflow now. The three profile totals sit side by side on a phone instead of taking a full card each, and **Save page** in the link-in-bio editor stays in view while the list of links scrolls. Browser only; no API or database change.
- **Link in bio.** A signed-in user can make one page of up to 20 links, shown at `/b/{handle}` (for profiles that allow only one link). The new **Link in bio** card on the profile page makes, edits (reorder, add, remove) and deletes it, shows the address with a copy button, and shows each entry's click count. Visitors see the title, a description and one button per link with the destination's site; every button goes through `/b/{handle}/{id}`, which counts the click (bots and repeat clicks within 30 seconds are skipped, like short links) and redirects. Destinations follow the same rules as short links: valid web addresses only, the host blocklist, Google Safe Browsing when it is on, and no links back to Ovi. A suspended owner's page and a blocked site stop working. Changing where an entry points restarts its count. One page per account; handles are lowercase and unique. Pages are marked `noindex` and are not in the sitemap. The page is managed from a signed-in browser session only (an API key gets a 403), is included in the data export, and is deleted with the account. New tables `BioPages` and `BioEntries` (migration `AddBioPages`).
- **Download your data and delete your account.** A new "Your data" card on the profile page offers **Download my data** (`GET /api/profile/export`: one JSON file with your account, API key names, every link and each click's time, referrer, device and browser, never a key) and **Delete account** (`DELETE /api/profile` with `{"confirm": "delete"}`; the page asks you to type the word). Deleting removes the account and its API keys, signs every device out, deletes all click history and erases where each link pointed; the links stay as deleted rows, so their codes can't be taken over by someone else, and open abuse reports about them are kept. Both work from a signed-in browser session only: an API key or the admin key gets a 403. Signing in again later starts a new, empty account. The privacy page now describes this. No database change.
- **Personal API keys.** Signed-in users can make up to five keys on their profile page (`POST /api/keys`; the key is shown once, and only its hash is stored), list them, and revoke them. A key (`ovi_…`, sent as `X-Api-Key`) acts as its owner for their own links, needs no `X-Ovi-Request` header, is never an admin and can't manage keys. It stops working at once when revoked or when the account is suspended, and wrong keys are throttled like the admin key. New table `ApiKeys` (migration `AddApiKeys`). A new public page, `/url-shortener-api`, documents every call with curl examples; it is in the sitemap and `llms.txt`, and `url-shortener-api` is reserved as a code.
- A **Profile** page at `/profile`, for signed-in users: your name, email and sign-in provider, how many links you have and how many are still active, your total clicks, and when you joined and last signed in. Open it from the account menu or from Settings. It is not indexed by search engines, and `profile` is now reserved and can't be used as a custom code. It comes from a new `GET /api/profile` (the admin API key has no account, so it gets a 404).
- Two new public pages that search engines can index, both in the sitemap and `llms.txt`: `/utm-link-builder` (the create card with a guide to the five UTM tags) and `/bitly-alternative` (what Ovi does, where it differs from a hosted shortener, and what it lacks). `utm-link-builder` and `bitly-alternative` are now reserved and can't be used as custom codes. The home page and every guide link to them. The README feature list mentions them and campaign tags.
- The create card has a **Campaign tags** section for UTM parameters (`utm_source`, `utm_medium`, `utm_campaign`, `utm_term`, `utm_content`). Filled-in tags are added to the destination before it is shortened, and a preview shows the final URL. The rest of the URL is left as typed: existing parameters keep their order and encoding, the `#fragment` stays last, and a tag already in the URL is replaced instead of repeated. Values are percent-encoded, and if the tags would take the link over the 2048-character limit, that is explained before it is sent. The tags stay filled in after a link is made, for the next one. Works on the home page, `/qr-code-generator` and the dashboard, signed in or not. Built in the browser only; the server still validates the final URL as before.
- After a visitor without an account makes their first link, a small card explains what signing in adds: custom codes, links that never expire (anonymous links last the configured number of days) and click stats. **Not now** hides it for good on that device; the choice is kept in `localStorage` only. The empty states on My Links, Analytics, QR Codes and the dashboard now say what the page will show and what to do next. The "add to home screen" tip already existed and is unchanged. Browser only; no API or database change.
- QR Codes has checkboxes, and **Print sheet** opens a printable page of the selected codes: each cell shows the QR code, the short URL and the destination. It always prints black on white, even in dark mode, and a cell never splits across pages. A sheet holds up to 48 codes, and expired links are left off because the server no longer serves their QR codes. The selection stays while you page or search. Built in the browser only, from the existing `/{code}/qr` images; no API or database change.
- New logo: a gradient chain link beside the Ovi wordmark. It replaces the old mark in the header, the sign-in dialog and the install banner, the favicon (`/favicon.ico` and `/favicon.svg`), the app icons (192, 512, maskable and the iOS touch icon) and the share image (`/og.png`, still 1200 by 630). The README shows the full logo (`docs/ovi-logo.png`). Browsers that installed the app may show the old icon until they refresh it.
- My Links has checkboxes for bulk actions, with a select-all box for the page. The selection stays while you page or search, and a bar offers **Copy links** (one short URL per line), **Export CSV** (code, short URL, destination, clicks, created and expires, with the same formula protection as the stats export) and **Delete**. Delete asks first, uses the existing delete call for each link, and says which links couldn't be deleted. Built in the browser only; no API or database change.
- Link stats: the Analytics page keeps the date range (7, 30 or 90 days) in the address (`?days=`), so it survives a reload and can be shared. Anything else falls back to 30 days. A new **Export CSV** button saves the daily clicks, referrers, devices and browsers on screen as a CSV file, built in your browser. Values that start with `=`, `+`, `-`, `@`, a tab or a carriage return are prefixed with `'` so spreadsheets don't run them as formulas. The picker offers 7, 30 and 90 days; the API itself accepts up to 365. The Stats dialog on My Links has the same range picker and button, but its range is not kept in the address.
- My Links can be sorted by newest, most clicked or expiring soon, using a new `sort` option on `GET /api/links` (`newest`, `clicks`, `expiring`; anything else is a 400). The sort, the search and the status filter are kept in the page address, so a reload or a shared link shows the same list. No database change.
- Style a QR code in the browser: pick the code and background colours, a size (256 to 2048 px) and an optional centre logo, then download an SVG or PNG. Use **Style QR** on a new link's result card, on `/links/qr-codes`, or on `/qr-code-generator`. A contrast check keeps the code scannable (dark on light, at least 4.5:1), and a logo switches on the highest error correction. The code is drawn on your device with the small MIT-licensed `uqr` library; the logo is never uploaded. The server's `/{code}/qr` PNG is unchanged.
- Fixed the Analytics page overflowing sideways on phones, which cut off the right side of the link details (the destination URL, the range picker, the stat tiles and the chart). A long destination URL now ends in an ellipsis and the card fits the screen. On desktop the same fix stops the card from clipping its own content.
- `privacy`, `terms`, `qr-code-generator` and `self-host` are reserved and can't be used as custom codes.
- Added `/favicon.ico` (16, 32 and 48 px) beside the SVG icon, so search results, feed readers and other tools that ask for it find the site's icon instead of a 404.

### Easier to find and share

- New pages for search engines and visitors: `/qr-code-generator` (a free QR code tool, with the shortener on it) and `/self-host` (how to run your own copy). Both are in the sitemap, have their own title, description and canonical link, and are linked from the home page.
- Shared links to Ovi now show a large preview image (`/og.png`), on every page.
- The README has a deploy button and a comparison with Shlink, YOURLS and Dub.

## 1.0.0 — 2026-11-21

The first release. Ovi can now be self-hosted from a published, versioned image: see "Run with Docker Compose" in the README.

### Versioned releases

- Images are tagged by version: `1.0.0`, `1.0` and `1`, plus `latest` for the newest release. `docker-compose.yml` uses `1`, so updates stay within 1.x. Builds from `main` are tagged `edge`.
- Each release has a GitHub Release with its notes from this changelog.

### ARM64 image

- The published image now runs on ARM64 as well as amd64, so Ovi works on a Raspberry Pi 4 or 5 (64-bit OS) and ARM cloud servers. `docker pull` picks the right one automatically.
- CI builds the ARM64 image on every change and runs it under emulation against the compose stack.

### Docker Compose

- New `docker-compose.yml` and `.env.example`: run Ovi with its own Postgres database with `docker compose up -d`. Only three values are required: the public URL, the admin API key and the database password.
- CI now smoke-tests the image through the compose file, including a restart, so the self-hosting path is checked on every change.

### Open source under the AGPL-3.0

- Ovi is now licensed under the [GNU Affero General Public License v3.0](https://github.com/goldi0002/ovi/blob/main/LICENSE). You can run, change and share it. If you run a changed version as a service for others, you must offer them its source code.
- Settings has a new **About** section linking to the source code, and the FAQ answers "Is Ovi open source?".

### Report a link

- New **Report a link** page (`/report`, linked in the header). Anyone can report a short link as phishing, malware, spam or something else, with optional details of up to 500 characters. No account is needed, and a report stores no IP address, user agent or account.
- Admins get a **Reports** tab in the Admin page, with a badge showing the number of open reports. It lists links with open reports, most reported first, with a count per reason and the latest details. Dismiss or mark as actioned closes a link's reports; delete the link or suspend its owner from the same row.
- New API: `POST /api/reports` (public, needs the `X-Ovi-Request` header, 202 on success), `GET /api/admin/reports` and `POST /api/admin/reports/{code}/resolve`. `GET /api/admin/overview` now includes `openReports`.
- Each client can send 10 reports an hour (`RateLimits__ReportPerHour`). A link keeps at most 50 open reports.
- `report` is now a reserved code and can't be used as a custom code.

### Unsafe sites are refused

- Ovi can now check destination URLs with Google Safe Browsing when you set `SafeBrowsing__ApiKey`. A site flagged for malware, phishing, unwanted software or harmful apps gets 400 with "This site is flagged as unsafe by Google Safe Browsing, so it can't be shortened."
- It applies to making a link, making many links (nothing is created if any line is flagged) and editing a link's URL. Existing links aren't re-checked.
- If Google is slow or down, the link is allowed. See the README's "Abuse protection" section.

### Custom codes and expiries for many links

- In **Many links**, upload a CSV file or paste CSV text whose first line is `url,code,expires_at`. Each row can have its own custom code and expiry; leave a cell empty for a random code or the batch expiry. The downloaded results file works too.
- The API takes `items` (`{ "url", "customCode", "expiresAt" }` each) instead of `urls` on `POST /api/links/bulk`. Errors are listed per row and nothing is created if any row is wrong.

### Shorten many links at once

- Signed-in users can switch the home page form to **Many links**, paste up to 25 URLs (one per line) and shorten them all in one go. One optional expiry applies to every link.
- If any line is wrong, nothing is shortened. Each bad line is listed with its line number and the reason, and your text stays in the field so you can fix it.
- Copy all the new short links at once, one per line in the same order, or download them as a CSV file (`url,short_url,code,expires_at`).
- New API endpoint: `POST /api/links/bulk` with `{ "urls": [...], "expiresAt": "optional" }`. It's for signed-in users and the API key. See the README's "Bulk create" section.
- A batch of N URLs counts as N links against the same rate limit as single create and edit (30 a minute by default). A refused or invalid batch costs nothing.
- A 429 from creating or editing a link now has a problem JSON body and a `Retry-After` header.

### Fixes

- Deleting a link now counts against the same per-minute limit as making and editing links (30 a minute by default). A burst of deletes gets 429 with a `Retry-After` header.
- Links to sites with non-ASCII domain names (for example `https://bücher.example/`) are now stored with the punycode host (`xn--bcher-kva.example`), so visiting them redirects. Before, every visit gave a server error. Links made before this fix redirect too.
- A request body that isn't valid JSON now gets 400, and a body over 64 KB gets 413, instead of a server error.
