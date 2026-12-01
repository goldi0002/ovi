# Documentation

The documentation is Markdown in `docs/`, built into a website with [MkDocs](https://www.mkdocs.org) and the Material theme, and published to GitHub Pages at <https://goldi0002.github.io/ovi/>. The README is a short front door that links here; the pages in `docs/` are the single source for everything else.

## Edit it

```bash
python3 -m venv .venv-docs && . .venv-docs/bin/activate
pip install -r docs-requirements.txt
mkdocs serve                  # http://127.0.0.1:8000, reloads as you save
mkdocs build --strict         # what CI runs: a broken link or a page missing from the nav fails the build
python3 scripts/check-docs.py # what CI also runs: the docs still match the code
```

- A new page needs an entry under `nav:` in `mkdocs.yml`. `docs/launch/` holds internal drafts and is left out of the site.
- Link to other pages by file (`[Configuration](configuration.md)`), not by address, so the build can check them.
- Screenshots live in `docs/screenshots/` and clips in `docs/demo/`.

## What must stay in sync

`scripts/check-docs.py` reads the code and fails when the docs fall behind it:

| In the code | Must appear in |
|---|---|
| every setting read from configuration (`config["X:Y"]`, `GetValue("X:Y")`) | the table in [Configuration](configuration.md) |
| every reserved short code (`Links/CodeGenerator.cs`) | [Rules and limits](api/rules.md) |
| every page in the sitemap (`Infrastructure/WebUiSetup.cs`) | the endpoint reference and `web/public/llms.txt` |
| every API route (`Map…("/api/…")`) | the [endpoint reference](api/endpoints.md) |
| every Markdown file in `docs/` | `mkdocs.yml` |

A change that adds a setting, a route, a reserved word or a page is not done until the docs say so. The user-facing description also goes in `docs/CHANGELOG.md` under **Unreleased**.

## Publishing

`.github/workflows/docs.yml` builds the site on every pull request that touches the docs (so a broken page is caught before merge) and, on `main`, pushes the result to the `gh-pages` branch. One-time setup by the repository owner: **Settings → Pages → Build and deployment → Source: Deploy from a branch → `gh-pages` / `(root)`**. The first deployment creates the branch.
