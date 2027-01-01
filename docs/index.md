# Ovi

**A URL shortener you can run yourself**, with QR codes and click stats that don't track people. One container and a Postgres database, on amd64 or ARM64.

Try it at **[getovi.link](https://getovi.link)**, or [run your own in two minutes](self-host.md).

[![Try it live](https://img.shields.io/badge/try%20it-getovi.link-black)](https://getovi.link)
[![Run with Docker Compose](https://img.shields.io/badge/run%20it-docker%20compose-2496ED?logo=docker&logoColor=white)](self-host.md)
[![Deploy to Render](https://render.com/images/deploy-to-render-button.svg)](https://render.com/deploy?repo=https://github.com/goldi0002/ovi)

![Shortening a link on Ovi: the short link, its QR code, and Copy, Open, QR code and Style QR buttons](screenshots/home.png)

| Your links | Click stats, in dark mode |
|---|---|
| ![The My Links page: search, a status filter, a Sort by menu, and short links with their destination, tags, clicks and status](screenshots/links.png) | ![Stats for one link: a 7, 30 or 90 day range, an Export CSV button, clicks per day, and the top referrers, devices and browsers](screenshots/stats-dark.png) |

Style a QR code in your browser: your colours, a size and an optional centre logo, downloaded as SVG or PNG.

![The Style QR dialog: a live preview, code and background colour fields with a contrast check, a size choice, a centre logo button, and SVG and PNG downloads](screenshots/qr-style.png)

The admin dashboard: totals, clicks over the last 14 days, top links, and tabs for users, links and reported links.

![The admin dashboard: totals for users, links and clicks, a clicks-per-day chart, top links, and tabs for users, links and reports](screenshots/admin.png)

## See it in action

Two short tours with no sound, on a phone-sized and a desktop-sized screen, in light and dark mode: shortening a link, searching and sorting, click stats with a range picker and CSV export, and styling a QR code. Select a clip for the full-quality MP4.

| Desktop (46 s) | Phone (33 s) |
|---|---|
| <a href="demo/ovi-desktop.mp4"><img src="demo/ovi-desktop.gif" alt="A silent tour of Ovi on a desktop screen: shorten a link, copy it, search and sort My Links, pick a stats range and export a CSV, style a QR code, and switch to dark mode" width="560"></a> | <a href="demo/ovi-mobile.mp4"><img src="demo/ovi-mobile.gif" alt="A silent tour of Ovi on a phone: shorten a link, My Links with search and sort, click stats, the QR code generator page, and dark mode" width="220"></a> |

## Features

- **Short links without an account.** Paste a URL and get a short link and a QR code. Anonymous links expire after 30 days.
- **Accounts with Google or GitHub** (optional): custom codes, your own expiry dates or none, and a list of every link you've made.
- **Many links at once**: paste up to 25 URLs, or upload a CSV with a custom code and expiry per link.
- **Click stats that respect visitors**: clicks per day, referring sites, devices and browsers. No IP addresses or full user agents are stored.
- **A QR code for every link**, as a crisp PNG, and a style editor in your browser: your colours, a size and a centre logo, downloaded as SVG or PNG.
- **An admin dashboard**: every user and link, totals, suspending accounts, and a queue of links people reported.
- **Abuse protection**: rate limits, a blocklist, an optional Google Safe Browsing check on new links, and a public **Report a link** page.
- **An HTTP API** with personal API keys (up to five per account, made on the profile page) and an admin API key, documented in the [API reference](api/index.md). A public page, `/url-shortener-api`, has curl examples.
- **A profile page**: your account, link totals, API keys, a link-in-bio page and your data.
- **Link in bio**: one public page of up to 20 counted links at `/b/{handle}`.
- **Your data is yours**: download everything tied to your account as JSON, or delete the account and its click history.
- **Edit and organise links**: change a destination or expiry without changing the code, search, filter, sort, bulk copy, export and delete, and print a sheet of QR codes.
- **Campaign tags (UTM)**: add `utm_source`, `utm_medium` and the rest to a link as you shorten it, with a preview of the final address.
- **Guide pages**: `/qr-code-generator` (a free QR code tool), `/utm-link-builder` (campaign tags), `/bulk-url-shortener` (up to 25 links at once, signed in), `/self-host` (how to run your own copy), `/bitly-alternative` (what Ovi does and doesn't do, compared with a hosted service) and `/url-shortener-api` (the API with curl examples) are public and listed in the sitemap, next to the `/privacy` and `/terms` pages.
- **Installable** as an app on phones and desktops, with light and dark mode.
- **Small and stateless**: one container, all data in Postgres, migrations on start. Several instances can share one database.

## Why Ovi

Ovi is for people who want a short-link service they can run in a couple of minutes, with stats that don't follow visitors around. How it compares with the usual self-hosted choices, going by their public documentation as checked on 1 December 2026 (check them for the details that matter to you):

| | **Ovi** | [Shlink](https://getshlink.org) | [YOURLS](https://yourls.org) | [Dub](https://dub.co) |
|---|---|---|---|---|
| Runs as | One container plus Postgres | A PHP server (Docker image or dist file) plus a database ([docs](https://getshlink.org/documentation/install-docker-image/)) | A PHP 8.1+ app on Apache with MySQL ([docs](https://yourls.org/docs/)) | A Next.js app plus Tinybird (ClickHouse), Upstash Redis and a MySQL database such as PlanetScale ([self-hosting guide](https://dub.co/docs/self-hosting/guide)) |
| Web UI included | Yes, in the same container | Separate web client, hosted or self-hosted ([repo](https://github.com/shlinkio/shlink-web-client)) | Yes, an admin interface ([repo](https://github.com/YOURLS/YOURLS)) | Yes, a dashboard ([docs](https://dub.co/docs/introduction)) |
| QR code for every link | Yes, built in | Yes ([docs](https://getshlink.org/documentation/some-features/)) | Via plugin ([example plugin](https://yourls.org/docs/development/examples/qrcode)) | Yes ([help](https://dub.co/help/article/custom-qr-codes)) |
| Click stats that never store IP addresses or full user agents | Yes, by design | Stores an anonymized IP by default; this can be changed ([docs](https://getshlink.org/documentation/tracking-visits/)) | Stores the IP address and user agent of each click in its log table ([schema](https://github.com/YOURLS/YOURLS/blob/master/includes/functions-install.php)) | Its hosted service collects the visitor's IP address, except for visitors in the EU ([privacy policy](https://dub.co/privacy)) |
| Licence | AGPL-3.0 | MIT | MIT | AGPL-3.0 core, with a commercial `/ee` part ([repo](https://github.com/dubinc/dub)) |

Choose Shlink if you want a mature, API-first service with many integrations, YOURLS for its plugin ecosystem, and Dub for a full link-management product. Choose Ovi if you want something small, with a UI and QR codes out of the box, and privacy-respecting stats from the first click. If something in the table is out of date, [open an issue](https://github.com/goldi0002/ovi/issues).

## Where to go next

| I want to... | Read |
|---|---|
| Run my own Ovi | [Self-host with Docker](self-host.md), or [deploy to Render](render.md) |
| Use the web app | [Using Ovi](using-ovi.md) |
| Turn on sign-in, admins or the Safe Browsing check | [Sign-in](sign-in.md), [Admins](admins.md), [Abuse protection](abuse-protection.md) |
| Look up a setting | [Configuration](configuration.md) |
| Script Ovi | [API overview](api/index.md) and the [endpoint reference](api/endpoints.md) |
| Change the code | [Development](development.md), [Testing](testing.md) and [CI and releases](ci-releases.md) |
| See what changed | [Changelog](CHANGELOG.md) |
