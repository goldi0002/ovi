# Block site (admin)

Status: built (v1). Owner of this file: pm. User guide: [Admins → Blocked sites](../admins.md#blocked-sites).

## Problem

A URL shortener makes abusive destinations look harmless: a short `getovi.link/xyz` hides a phishing page. Admins could delete one link or suspend one account, but not stop a *site*. Blocking a site meant editing `Links__BlockedHosts` on the host and restarting the service, so it was slow, needed access to the settings, and had no record of why. Google Safe Browsing only knows pages that are already listed, so a fresh phishing site gets through for a while.

## Decisions

- **Stored in the database, read into memory.** A `BlockedSites` table (host, optional reason, when, which admin), kept in memory by one service so the redirect path never queries it. A change applies at once on the server that made it, and on other servers within `Links:BlockedSitesRefreshSeconds` (30).
- **It adds to `Links:BlockedHosts`; it doesn't replace it.** The setting keeps working and is shown read-only, because it can't be edited from the app and some operators rely on it.
- **A site blocks its subdomains**, the same rule as the setting. Names are compared in one normal form (lowercase, punycode, no trailing dot).
- **One block, everywhere it matters:** creating, bulk creating and editing a link, a redirect, a QR code and a link-in-bio entry all ask the same service, so there is no path that forgets.
- **No per-link count, no auto-delete.** Blocked links stay in the database and simply return 410; unblocking restores them. Nothing is lost by a mistake.
- **Hard to hurt yourself:** a one-word name such as `com`, IPv6 and odd characters are refused, so is this server's own address, and the list is capped at 1,000 sites. The button always asks first and names the site.

## User stories

1. As an admin looking at a link (or a report) to a bad site, I block the whole site in one click, after confirming.
2. As an admin, I can block a site by typing its name or pasting a link, and note why.
3. As an admin, I can see what is blocked, who blocked it, when and why, and undo it.
4. As an operator, I can still use `Links__BlockedHosts`, and I can see those sites in the dashboard.
5. As a visitor following a link to a blocked site, I see the standard "This link has been disabled" page.

## Acceptance criteria

- [x] Admin only (401 and 403 tested; the existing "every admin route is guarded" test covers the new routes); a signed-in admin needs the CSRF header.
- [x] Blocking applies to existing links immediately, even ones the redirect cache has just served, and to QR codes and link-in-bio entries.
- [x] New, bulk and edited links to a blocked site, or any subdomain, are refused; look-alikes (`notevil.example`, `evil.example.org`) and the parent of a blocked subdomain are not.
- [x] Any spelling of the same site is the same site (case, trailing dot, port, path, Unicode or punycode).
- [x] A block survives a restart and is picked up by another server after the refresh period (tested with a fake clock).
- [x] Duplicates, a blocked parent and the setting all give 409; bad names and reasons give 400 and store nothing.
- [x] Buttons on the Links and Reports tabs, a Blocked sites tab, confirm dialogs and error messages; tested with vitest, and checked by eye in a real browser.
- [x] Documented, with a changelog entry and a migration.

## Out of scope for v1

Blocking by pattern or by IP range, importing a list, expiring a block, a count of how many links a block affects, automatically blocking when a report is marked actioned, and an audit log beyond who and when.
