# Admins

There are two ways to be an admin:
- **The API key** (`Auth__ApiKey`): for scripts, and as a fallback.
- **Your own account:** sign in with Google or GitHub using an email listed in `Auth__AdminEmails` (comma-separated, e.g. `you@gmail.com`). The **Admin** item then appears in the header.

How the role checks work:
- **Server-side only.** The browser can't grant or claim it: a role header, a guessed key or a changed page gets nothing. The Admin item in the UI is only a shortcut.
- **Verified emails only.** Admin rights need an email the provider confirmed. That's Google's `email_verified`, or GitHub's primary verified address. An account showing an unverified copy of an admin's email gets nothing.
- **Checked on every request.** The session holds just an account id. Each `/api` request loads the account and checks it against the current `Auth__AdminEmails`, so removing an email (and redeploying) or suspending a user takes effect on their next request, not when their cookie expires.
- **Guarded by one group.** Every `/api/admin` route is in a single route group behind an admin-only filter: 401 without credentials, 403 for signed-in non-admins. A test fails if any admin route is missing it.
- **Suspended users:**
  - They are signed out and refused on every API call, and can't sign in again, with either provider: accounts with the same verified email are [joined](sign-in.md), and a suspension of one applies to all. If two accounts were left apart because each has a link-in-bio page, restore both.
  - Their links return 410 until an admin restores them.
  - Admins can't suspend themselves or another admin; take the email off the list first.

## Blocked sites

When a site is being used for abuse (a phishing page, say), block the whole site. Nobody can shorten a link to it, and every link already made to it stops working, with no restart or settings change.

- **From a link:** on the **Links** tab, press the **Block site** button on a row (the stop sign). On the **Reports** tab, **Block site** does the same for a reported link. Both ask first and name the site. Once a site is blocked, its links show a **Site blocked** badge there and the button goes away.
- **By name:** on the **Blocked sites** tab, type a site name such as `evil.example`, or paste any link to it, add an optional reason and press **Block site**.
- **Subdomains too:** blocking `evil.example` also blocks `www.evil.example` and `a.b.evil.example`, but not `notevil.example` or `evil.example.org`. Block the exact site you mean: blocking `wasmer.app` would block every site hosted there.
- **What people see:** a link to a blocked site shows the "This link has been disabled" page (410), and so does its QR code and a link-in-bio entry. Creating or editing a link to it fails with "Links to this site can't be created."
- **Undo it:** **Unblock** on the same tab. The links work again.
- **Names are compared in one normal form** (lowercase, punycode, no trailing dot), so `Evil.COM.` and `evil.com` are the same site. A port or path you paste is ignored.
- **What can't be blocked:** a single word such as `com`, this server's own address, and a site that is already blocked (its parent too). Up to 1,000 sites can be blocked here.
- **The setting still works.** Sites in [`Links__BlockedHosts`](configuration.md) are listed read-only at the bottom of the tab. They can only be changed in the settings, and unblocking a site here doesn't lift them.

The list is kept in the database and read into memory, so redirects don't query it. A change you make applies on this server at once; on another server it applies within `Links__BlockedSitesRefreshSeconds` (30 seconds by default). Blocking is one more layer, next to [Safe Browsing](abuse-protection.md), which only knows pages Google has already listed. The API is `GET`, `POST` and `DELETE` on `/api/admin/blocked-sites` (see the [endpoint reference](api/endpoints.md)).
