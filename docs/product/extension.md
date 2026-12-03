# Browser extension

Status: built (v1). Tracks issue #72 (the other half; the [command-line tool](cli.md) shipped first). Owner of this file: pm. User guide: [Browser extension](../extension.md).

## Problem

Shortening a link means opening the site. A button in the browser makes it one click on the page you already have open.

## Decisions

- **Plain JavaScript, no build step and no dependencies**, so there is nothing to compromise and anyone can read the whole extension. One codebase for Chrome and Firefox (Manifest V3).
- **The personal API key**, as the CLI does. No sign-in with cookies, so the extension never touches the CSRF header or the session.
- **No server change.** An extension with host permission may call the API without CORS, and the existing key endpoints are enough.
- **Smallest permissions:** `activeTab` and `storage`, plus access to getovi.link; a self-hosted server is asked for at runtime. No background script, content scripts or analytics.
- **Distributed as `ovi-extension.zip` on each GitHub Release**, built and checked by CI. Publishing in the Chrome and Firefox stores is separate, needs the owner's developer accounts and is not part of v1.

## User stories

1. As a user, I enter my server and key once, and the extension checks them before saving.
2. As a user, I click the button and get the current page's short link, copied.
3. As a user, I can set a custom code and an expiry.
4. As a self-hoster, I point it at my own server, and it asks permission for that server only.
5. As a privacy-minded user, I can see it asks for almost nothing and sends my key nowhere else.

## Acceptance criteria

- [x] Uses the per-user API key; no analytics; minimal manifest permissions (checked in CI by `scripts/package-extension.py`).
- [x] Refuses `http://` servers except localhost, refuses redirects, sends no cookies, never shows the key in an error.
- [x] Only `http` and `https` pages can be shortened.
- [x] Logic tested with Node's built-in runner; the popup was driven in real Chromium against a stub server (key rejected, key accepted, shorten, copy).
- [x] Documented, and attached to each release with a checksum.
- [ ] Published in the Chrome Web Store and Firefox Add-ons (needs the owner's accounts).

## Out of scope for v1

A right-click menu item, a keyboard shortcut, showing an earlier short link for the same page, QR codes and stats in the popup, and Safari.
