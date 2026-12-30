<p align="center"><img src="docs/ovi-logo.png" alt="Ovi" width="420"></p>

# Ovi

[![CI](https://github.com/goldi0002/ovi/actions/workflows/ci.yml/badge.svg)](https://github.com/goldi0002/ovi/actions/workflows/ci.yml)
[![Docs](https://github.com/goldi0002/ovi/actions/workflows/docs.yml/badge.svg)](https://goldi0002.github.io/ovi/)
[![License: AGPL-3.0](https://img.shields.io/badge/license-AGPL--3.0-blue)](LICENSE)
[![Image](https://img.shields.io/badge/image-ghcr.io%2Fgoldi0002%2Fovi-blue)](https://github.com/goldi0002/ovi/pkgs/container/ovi)

**A URL shortener you can run yourself**, with QR codes and click stats that don't track people. One container and a Postgres database, on amd64 or ARM64.

**[Try it live at getovi.link](https://getovi.link)** (no account needed) · **[Run your own](#quick-start)** · **[Documentation](https://goldi0002.github.io/ovi/)**

![Shortening a link on Ovi: the short link, its QR code, and Copy, Open, QR code and Style QR buttons](docs/screenshots/home.png)

## Quick start

You need Docker with Compose. Nothing to build.

```bash
curl -O https://raw.githubusercontent.com/goldi0002/ovi/main/docker-compose.yml
curl -o .env https://raw.githubusercontent.com/goldi0002/ovi/main/.env.example
# Edit .env: set OVI_PUBLIC_URL, OVI_API_KEY (openssl rand -hex 32) and POSTGRES_PASSWORD (openssl rand -hex 24)
docker compose up -d
```

Ovi is then on http://localhost:8080. Sign in as the admin with **Sign in → Admin? Use an API key** and the `OVI_API_KEY` value. Upgrading is `docker compose pull && docker compose up -d`.

## Why Ovi

- **Small to run.** One container and Postgres. The web app, the API and the QR codes are all in that container.
- **Your visitors aren't tracked.** A click stores the time, the referring site's name, a device type and a browser type. No IP addresses and no full user agents, by design.
- **Useful on day one.** A web UI, a QR code for every link and click stats come built in, with no plugins or separate web client.

Choose [Shlink](https://getshlink.org) for a mature, API-first service with many integrations, or [YOURLS](https://yourls.org) for its plugin ecosystem. The [full comparison](https://goldi0002.github.io/ovi/#why-ovi) has sources for each point.

## Screenshots

| Your links | Click stats, in dark mode |
|---|---|
| ![The My Links page: search, a status filter, a Sort by menu, and short links with their destination, tags, clicks and status](docs/screenshots/links.png) | ![Stats for one link: a 7, 30 or 90 day range, an Export CSV button, clicks per day, and the top referrers, devices and browsers](docs/screenshots/stats-dark.png) |

## Features

- **Short links without an account.** Paste a URL and get a short link and a QR code. Anonymous links expire after 30 days.
- **Accounts with Google or GitHub** (optional): custom codes, your own expiry dates or none, editing, and a list of every link you've made.
- **Many links at once**: paste up to 25 URLs, or upload a CSV with a custom code and expiry per link.
- **Click stats that respect visitors**: clicks per day, referring sites, devices and browsers. No IP addresses or full user agents are stored.
- **A QR code for every link**, and a style editor in your browser: your colours, a size and a centre logo, as SVG or PNG.
- **Link in bio**: one public page of up to 20 counted links.
- **An HTTP API** with personal API keys, plus an admin API key.
- **A [command-line tool](https://goldi0002.github.io/ovi/cli/) and a [browser extension](https://goldi0002.github.io/ovi/extension/)** that work with your own server.
- **Campaign tags (UTM)** added as you shorten.
- **An admin dashboard**: users, links, totals, suspending accounts and a queue of reported links.
- **Abuse protection**: rate limits, a blocklist, an optional Google Safe Browsing check and a public **Report a link** page.
- **Your data is yours**: download everything as JSON, or delete your account.
- **Small and stateless**: one container, all data in Postgres, migrations on start. Several instances can share one database.

**Coming in the next release** (on `main` now, not yet in the `:1` image): password-protected links, one-time and click-limited links, tags on links, and a redesigned web app, which the screenshots show.

## Documentation

| | |
|---|---|
| [Self-host with Docker](https://goldi0002.github.io/ovi/self-host/) | Compose, plain Docker, reverse proxy |
| [Deploy to Render](https://goldi0002.github.io/ovi/render/) | A free-plan blueprint with Neon Postgres |
| [Using Ovi](https://goldi0002.github.io/ovi/using-ovi/) | The web app, page by page |
| [Configuration](https://goldi0002.github.io/ovi/configuration/) | Every setting, sign-in, admins, abuse protection |
| [Command-line tool](https://goldi0002.github.io/ovi/cli/) | `ovi shorten`, `list` and `delete` from a terminal |
| [Browser extension](https://goldi0002.github.io/ovi/extension/) | Shorten the page you're on in Chrome, Edge, Brave or Firefox |
| [API reference](https://goldi0002.github.io/ovi/api/) | Every route, rules and limits, examples |
| [Development](https://goldi0002.github.io/ovi/development/) | Run locally, tests, CI, releases |
| [Changelog](https://goldi0002.github.io/ovi/CHANGELOG/) | What changed, newest first |

The documentation is Markdown in [`docs/`](docs), built with MkDocs. To read or edit it locally, see [`docs/documentation.md`](docs/documentation.md).

## Development

```bash
dotnet build && dotnet test               # backend; needs Docker for the Postgres container
cd web && npm ci && npm run typecheck && npm run build && npm test
```

See [`docs/development.md`](docs/development.md) to run it locally and [`docs/testing.md`](docs/testing.md) for how the tests work.

## License

Ovi is free software under the [GNU Affero General Public License v3.0](LICENSE) (AGPL-3.0-only). You can use, change and share it. If you run a modified Ovi as a network service, the AGPL requires you to offer its users the source of your version; the [licensing page](https://goldi0002.github.io/ovi/licensing/) says which files point at the source. All of Ovi's dependencies use permissive licences (MIT, Apache-2.0, ISC, PostgreSQL), which are compatible with the AGPL.
