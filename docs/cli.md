# Command-line tool

`ovi` is a small command-line program that shortens links on any Ovi server, [getovi.link](https://getovi.link) or your own. It is one self-contained file: there is nothing else to install.

It needs a [personal API key](api/keys.md#personal-api-keys) (make one on your profile page) or, on your own server, the admin key.

## Install

Download the file for your system from the [latest release](https://github.com/goldi0002/ovi/releases/latest), check it against `SHA256SUMS`, make it executable and put it on your `PATH`:

```bash
sha256sum --check --ignore-missing SHA256SUMS
chmod +x ovi-linux-x64 && sudo mv ovi-linux-x64 /usr/local/bin/ovi
```

The macOS files aren't signed. If macOS refuses to open one, run `xattr -d com.apple.quarantine ./ovi-osx-arm64` once. On Windows, the file is `ovi.exe`.

To build it yourself: `dotnet publish cli/Ovi.Cli -c Release -r linux-x64`.

## Sign in once

```bash
ovi login
```

It asks for the server (press Enter for `https://getovi.link`) and your key, which isn't shown as you type. It checks the key with the server and only then saves it. For your own server use `ovi login --server https://ovi.example.com`.

The settings are saved in `~/.config/ovi/config.json` (`%APPDATA%\ovi\config.json` on Windows), readable only by you. Ovi warns if the file is readable by others.

## Settings

Highest wins:

1. `--server URL` (on any command).
2. The `OVI_URL` and `OVI_API_KEY` environment variables, good for CI.
3. The file saved by `ovi login`.

There is no `--key` option on purpose: a key on the command line shows up in the process list and in shell history.

The server must be `https://`, except `http://localhost` and `http://127.0.0.1` for development. It can't include a user name, path, query or fragment. The key is sent only to that server, in the `X-Api-Key` header. The tool never follows a redirect, so a server can't send your key somewhere else.

## Commands

### `ovi shorten`

```bash
ovi shorten https://example.com/some/long/path     # prints the short link
ovi shorten https://example.com --code docs --expires 30d
ovi shorten https://a.example https://b.example     # several at once
cat urls.txt | ovi shorten -                        # one URL per line
```

- One URL makes one link. Several URLs, or `-`, are made together with the [bulk endpoint](api/bulk.md): up to 25, all or nothing. Short links are printed one per line, in the order you gave.
- `--code CODE` picks the short code. It works with a single URL only.
- `--expires WHEN` takes a date (`2030-01-01`), a date and time (`2030-01-01T09:00:00Z`) or a span from now (`12h`, `30d`, `2w`). Dates without a time zone are UTC. A date in the past is refused before anything is sent.
- `--copy` copies the first short link to the clipboard (`pbcopy`, `clip`, `wl-copy` or `xclip`). If none is found it says so and still prints the link.
- `--json` prints the server's link object (one URL) or an array of them (several).

### `ovi list`

```bash
ovi list                       # your 20 newest links
ovi list --limit 100 --search docs
ovi list --json
```

Shows the code, short link, destination, clicks and expiry. `--limit` is 1 to 100.

### `ovi delete`

```bash
ovi delete docs          # asks "Delete docs? [y/N]"
ovi delete docs --yes    # no question, for scripts
```

With input piped in and no `--yes`, it refuses (exit 2) instead of guessing.

### `ovi --help` and `ovi --version`

## Exit codes

| Code | Meaning |
|---|---|
| 0 | Done. |
| 1 | The server refused the request (a 4xx or 5xx, such as a bad URL, a taken code, a wrong or revoked key, or the rate limit), or you answered no to a delete. |
| 2 | Wrong usage: an unknown command or option, a missing argument, a bad `--expires`, or more than 25 URLs. Nothing was sent. |
| 3 | No server or key is set, or the server can't be reached (or answered with a redirect). |

Errors go to standard error, one line per problem, for example `urls[1]: Enter a full web address…`. When the rate limit is hit the line says how many seconds to wait. A wrong or revoked key tells you to run `ovi login`. The key is never printed.

## In scripts

```bash
export OVI_URL=https://getovi.link OVI_API_KEY="$OVI_KEY"
short=$(ovi shorten "$RELEASE_URL" --expires 90d) || exit 1
echo "Download: $short"
```
