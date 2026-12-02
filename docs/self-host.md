# Self-host with Docker Compose

The quickest way to run your own Ovi: the app and a Postgres database, from the published image. It runs on amd64 and ARM64 (a Raspberry Pi 4 or 5 with a 64-bit OS, or an ARM cloud server).

```bash
curl -O https://raw.githubusercontent.com/goldi0002/ovi/main/docker-compose.yml
curl -o .env https://raw.githubusercontent.com/goldi0002/ovi/main/.env.example
# Edit .env: set OVI_PUBLIC_URL, OVI_API_KEY (openssl rand -hex 32) and POSTGRES_PASSWORD (openssl rand -hex 24)
docker compose up -d
```

Ovi is then on http://localhost:8080.

The `.env` file holds the values `docker-compose.yml` passes to Ovi:

| `.env` variable | Passed to Ovi as | Required | Notes |
|---|---|---|---|
| `OVI_PUBLIC_URL` | `App__PublicBaseUrl` | yes | The address people use, e.g. `https://links.example.com`. Short links and QR codes are built from it |
| `OVI_API_KEY` | `Auth__ApiKey` | yes | The admin key, at least 32 characters (`openssl rand -hex 32`) |
| `POSTGRES_PASSWORD` | the database password | yes | Letters and digits only (`openssl rand -hex 24`) |
| `OVI_PORT` | the published port | no | Default `8080` |
| `OVI_IMAGE` | the image to run | no | Default `ghcr.io/goldi0002/ovi:1` |
| `GOOGLE_CLIENT_ID`, `GOOGLE_CLIENT_SECRET`, `GITHUB_CLIENT_ID`, `GITHUB_CLIENT_SECRET` | `Auth__Google__*`, `Auth__GitHub__*` | no | [Sign-in](sign-in.md). Uncomment the matching lines in `docker-compose.yml` |
| `ADMIN_EMAILS` | `Auth__AdminEmails` | no | [Admins](admins.md) |
| `SAFE_BROWSING_API_KEY` | `SafeBrowsing__ApiKey` | no | [Abuse protection](abuse-protection.md) |

Any other [setting](configuration.md) can be added under `environment:` in `docker-compose.yml` as its environment variable name. Sign in as the admin with **Sign in → Admin? Use an API key** and the `OVI_API_KEY` value. The database lives in the `ovi-db` volume, and migrations run on start, so upgrading is `docker compose pull && docker compose up -d`. The compose file uses the `1` image tag, so that picks up every 1.x release but never a 2.0 that could need changes on your side (see [Image tags](ci-releases.md#image-tags)).

For a public site, put a reverse proxy with TLS in front of it. With [Caddy](https://caddyserver.com), which gets the certificate for you, a `Caddyfile` of

```
links.example.com {
    reverse_proxy localhost:8080
}
```

is enough. Set `OVI_PUBLIC_URL` to that address, and see [Deploying behind a reverse proxy](configuration.md#deploying-behind-a-reverse-proxy) so rate limits see real client IPs. Sign-in with Google or GitHub, admin emails and the Safe Browsing check are commented out in `docker-compose.yml`: uncomment the lines you need and set the values in `.env`.

# Run with Docker

To use your own Postgres instead, build or pull the image and pass the settings yourself:

```bash
docker build -t ovi .
docker run -d -p 8080:8080 \
  -e DATABASE_URL='postgresql://user:pass@host/db?sslmode=require' \
  -e Auth__ApiKey='a-long-random-secret' \
  -e App__PublicBaseUrl='https://your.domain' \
  ovi
```

The container runs as a non-root user. It keeps no local state: all data is in Postgres.
