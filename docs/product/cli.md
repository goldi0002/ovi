# Command-line tool (`ovi`)

Status: built (v1), release pipeline included; stack and scope decided by the owner on 2026-12-02. Tracks issue #72. Owner of this file: pm. User guide: [Command-line tool](../cli.md).

## Problem

Shortening a link means opening the site. People who live in a terminal, scripts and CI jobs, and self-hosters who want to shorten from a cron job or a deploy step, have the HTTP API and personal API keys but no ready tool. Everyone has to write the same `curl` call and error handling.

## Decisions (owner)

- **A single self-contained .NET binary**, written in C# in this repo under `cli/`, published as GitHub Release assets for Linux, macOS and Windows. No runtime to install.
- **CLI first.** The browser extension (the other half of #72) is a separate pull request afterwards, so this change stays one topic.

## Who it is for

- A person with a personal API key (made on the profile page) on a signed-in account, on any Ovi server: getovi.link or their own.
- The admin API key also works, because the CLI just sends whatever key it is given in `X-Api-Key`.
- Anonymous use is out of scope: the CLI needs a key.

## User stories

1. As a user, I run `ovi login` once, give my server and key, and never type them again.
2. As a user, I run `ovi shorten https://example.com/long/path` and get the short link on one line, ready to pipe or paste.
3. As a script author, I pipe a list of URLs in and get one short link per line, in the same order.
4. As a user, I choose a custom code and an expiry when I shorten.
5. As a user, I list my recent links and delete one, without opening the site.
6. As a script author, I get stable exit codes and `--json` output, and a failed call never prints my key.

## Commands (v1)

| Command | What it does |
|---|---|
| `ovi login [--server URL]` | Asks for the server (default `https://getovi.link`) and the key, checks it with `GET /api/links?pageSize=1`, and saves both. The key is read without echo. |
| `ovi shorten <url>... [--code CODE] [--expires DATE\|30d] [--copy] [--json]` | `POST /api/links` for one URL. Several URLs, or `-` to read lines from stdin, use `POST /api/links/bulk` (up to 25, all or nothing). Prints the short URL, one per line. `--code` is for a single URL only. |
| `ovi list [--limit N] [--search TEXT] [--json]` | `GET /api/links`: code, short URL, destination, clicks, expiry. |
| `ovi delete <code>` | `DELETE /api/links/{code}`. Asks to confirm unless `--yes`. |
| `ovi --version`, `ovi --help` | |

Out of v1: stats, edit, QR download and config editing beyond `login`. They are one `GET`/`PATCH` away and can follow.

## Settings

Highest wins: command-line flag, then `OVI_URL` and `OVI_API_KEY` environment variables, then the config file.

- Config file: `$XDG_CONFIG_HOME/ovi/config.json` (`~/.config/ovi/config.json`), `%APPDATA%\ovi\config.json` on Windows. Created with owner-only permissions (0600). It holds the server URL and the key.

## Acceptance criteria

**Behaviour**

1. `ovi shorten <url>` prints only the short URL and exits 0. With `--json` it prints the API's link object(s).
2. Several URLs or `-` use the bulk endpoint; output order matches input. More than 25 is refused with a clear message before any request.
3. `--expires` accepts an ISO date or time (`2030-01-01`, `2030-01-01T00:00:00Z`) or a relative `30d`, `12h`, `2w`, and is sent as UTC `expiresAt`. A past date is refused locally.
4. API errors (RFC 7807) are shown as one human line per problem, using the `errors` map (for example `urls[1]: Enter a full web address…`), and the exit code is non-zero. A 429 shows the `Retry-After` seconds.
5. Exit codes: `0` success, `1` the server refused (4xx/5xx), `2` bad usage, `3` can't reach the server or no key configured.
6. `--copy` puts the first short URL on the clipboard when the platform has one (`pbcopy`, `clip`, `wl-copy`, `xclip`) and says so; if none is found it still prints the URL and exits 0.

**Security and privacy**

7. The key is only ever sent in `X-Api-Key` to the configured server. Redirects are not followed with the header, and the key never appears in output, logs, errors or `--json`.
8. The server must be `https://`, except `http://localhost` and `http://127.0.0.1` (for development). Anything else is refused.
9. The config file is written with 0600 on Unix, and the CLI warns if it finds it group- or world-readable.
10. No telemetry, no update check, no network call other than the Ovi server.

**Quality**

11. Tests cover every command and every acceptance criterion above: unit tests with a fake HTTP handler, and an end-to-end test that runs the CLI against the real API in the existing test factory.
12. Release: on a version tag, CI builds self-contained single-file binaries for `linux-x64`, `linux-arm64`, `osx-x64`, `osx-arm64` and `win-x64`, publishes them with a `SHA256SUMS` file as GitHub Release assets, and the release notes say how to verify them. Build jobs hold no push permission, like the image jobs.
13. Docs: a new `docs/cli.md` page (install, `login`, every command, exit codes, scripting examples) in the nav, linked from the API overview and the README; a `docs/CHANGELOG.md` entry; `scripts/check-docs.py` still passes.
14. The CLI has no new NuGet dependencies beyond what the licence check allows (MIT, Apache-2.0, PostgreSQL); prefer none, using `System.CommandLine` only if it is MIT and current.

## Not in scope

- The browser extension (next PR).
- Anonymous shortening, OAuth or browser-based login from the CLI.
- Self-update, shell completions, package managers (Homebrew, winget, apt). Release assets only for now.
- Any server change. If the API turns out to need one, that is a separate decision.

## Open questions for the owner

1. **Binary size.** Self-contained single-file .NET binaries are around 10 to 15 MB each; trimming or Native AOT can cut that but constrains the libraries. Default: self-contained, single file, trimmed if it stays reliable.
2. **Name on disk.** `ovi` on Linux and macOS, `ovi.exe` on Windows. Default: yes.
3. **macOS signing.** Unsigned binaries trigger Gatekeeper warnings until notarised, which needs an Apple developer account. Default: ship unsigned and document `xattr -d com.apple.quarantine`.
