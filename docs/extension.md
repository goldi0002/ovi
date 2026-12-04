# Browser extension

The Ovi extension shortens the page you're on. Click its button, then **Shorten and copy**: the short link is on your clipboard. It works with [getovi.link](https://getovi.link) or your own server, and uses a [personal API key](api/keys.md#personal-api-keys) (make one on your profile page), the same as the [command-line tool](cli.md).

It runs in Chrome, Edge, Brave and other Chromium browsers, and in Firefox 115 or newer.

## Install

Each [release](https://github.com/goldi0002/ovi/releases/latest) has `ovi-extension.zip`, built by CI and listed in `SHA256SUMS`. It isn't in the browser stores yet, so you load it yourself:

1. Download `ovi-extension.zip` and unzip it into a folder you'll keep (the browser reads the files from there).
2. **Chrome, Edge, Brave:** open `chrome://extensions`, turn on **Developer mode**, choose **Load unpacked** and pick the folder.
3. **Firefox:** open `about:debugging#/runtime/this-firefox` and choose **Load Temporary Add-on**, then pick `manifest.json` in the folder. Firefox forgets a temporary add-on when it closes, so you'd load it again each time until it is published.

Pin the Ovi button to the toolbar if you like.

## Set up

Open the popup and enter your key. The server is `https://getovi.link` unless you change it. **Save** checks the key against the server and saves it only if the server answers as an Ovi server and accepts the key, so a mistyped address or key isn't kept. If you've tried too many times, it says how long to wait. The browser asks once to let the extension talk to that server; allow it.

The key is kept in this browser (`storage.local`, not synced to your other devices) and is sent only to your server, in the `X-Api-Key` header. **Settings → Remove key** deletes it.

## Use it

1. Open any web page and click the Ovi button.
2. **Shorten and copy.** The short link appears and is copied. Press **Copy** to copy it again.
3. Under **Options** you can choose a custom code (3 to 32 letters, digits, `-` or `_`) and an expiry (never, 1 day, 7 days, 30 days or 1 year).

Only `http` and `https` pages can be shortened, so the button does nothing on browser pages such as `chrome://extensions`. Every click that shortens makes a new link; it doesn't look for an earlier one. The same [rules and rate limits](api/rules.md) as the website apply, and a refusal shows the server's reason.

## What it can do

The extension asks for as little as it can:

| Permission | Why |
|---|---|
| `activeTab` | To read the address of the page you opened the popup on, and only then |
| `storage` | To remember your server and key |
| `https://getovi.link/*` | To call the default server |
| Optional: any `https://` site, `http://localhost` and `http://127.0.0.1` | Only when you enter your own server, and only for that server (the browser asks) |

It has no background script, no content scripts, no analytics or tracking, and loads no code from the internet. It never reads page content. It never follows a redirect with your key, accepts only `https://` servers (plus localhost) and sends no cookies. CI checks the manifest on every change, so a pull request can't widen these permissions without failing.

## Build and test it

The extension is plain JavaScript in `extension/`, with no build step and no dependencies. Run its tests with Node 22 or newer:

```bash
node --test extension/test/*.test.js
python3 scripts/package-extension.py ovi-extension.zip   # checks the manifest and makes the zip
```

To try the current code, load the `extension/` folder as described above.
