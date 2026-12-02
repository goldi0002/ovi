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
  - They are signed out and refused on every API call, and can't sign in again.
  - Their links return 410 until an admin restores them.
  - Admins can't suspend themselves or another admin; take the email off the list first.
