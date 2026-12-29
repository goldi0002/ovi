# Sign-in with Google and GitHub

Each provider turns on when both its client id and secret are set. Use the site's public address (e.g. `https://ovi.onrender.com`) in place of `<site>` below.

**Google**
1. In the [Google Cloud Console](https://console.cloud.google.com/apis/credentials), create a project, set up the **OAuth consent screen** (External, app name "Ovi", scopes `openid`, `email`, `profile`), then **Create credentials → OAuth client ID → Web application**.
2. Add the authorized redirect URI `<site>/auth/callback/google`.
3. In Render, set `Auth__Google__ClientId` and `Auth__Google__ClientSecret`.
4. Publish the consent screen (**Publishing status → In production**); until then only test users you list can sign in.

**GitHub**
1. Go to **GitHub → Settings → Developer settings → [OAuth Apps](https://github.com/settings/developers) → New OAuth App**.
2. Set the homepage URL to `<site>` and the authorization callback URL to `<site>/auth/callback/github`.
3. Generate a client secret, then set `Auth__GitHub__ClientId` and `Auth__GitHub__ClientSecret` in Render.

For local development, register separate apps with `http://localhost:5080` as the site, and put their values in [user secrets](https://learn.microsoft.com/aspnet/core/security/app-secrets) (`dotnet user-secrets set Auth:GitHub:ClientId …` in `src/Ovi.Api`).

How it works:
- After the provider sends the person back, Ovi creates or updates their account. It stores only the provider, the provider's id, a name and an email.
- **One account per verified email.** Google and GitHub open the same account when both confirmed the same email (Google's `email_verified`, or GitHub's primary verified address; capitals don't matter). An email that isn't verified never joins an account, because anyone could claim it.
- **Older duplicates are merged at the next sign-in**, from either provider, into the oldest account. Links (with their clicks and tags), API keys and the link-in-bio page move with it. A browser that was signed in to the newer account has to sign in again. A merge can't be undone.
- **Two link-in-bio pages stay two accounts.** An account has room for one page, so accounts that each have one are left apart. Delete one of the pages and sign in again to merge them.
- Ovi then sets an HttpOnly, `SameSite=Lax`, `Secure` session cookie that lasts 30 days and renews while in use.
- The cookie carries a security stamp that is checked against the account on every request. Logging out changes it, so a copied cookie stops working too (that ends every session for the account, on every device).
- The keys that encrypt the cookie are stored in Postgres, so deploys and restarts don't sign anyone out. Set `DataProtection:CertificatePath` to encrypt that key ring with a certificate: without it, anyone who can read the database can read the keys.
- Requests that change data with the cookie must carry `X-Ovi-Request: 1`, which other sites can't add, so they can't act as a signed-in user (CSRF).
- A cancelled or failed sign-in returns to `/?login=failed`, and the UI shows a message.
