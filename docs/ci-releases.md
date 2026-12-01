# CI and releases

[`.github/workflows/ci.yml`](https://github.com/goldi0002/ovi/blob/main/.github/workflows/ci.yml) runs on every pull request, on pushes to `main` and on version tags. It:

1. Builds in Release mode and runs the tests with coverage. The results and the coverage report are uploaded as a `test-results` artifact.
2. Checks every NuGet package, including transitive ones, for a disallowed license or a known vulnerability (`scripts/check-packages.py`), and tests the scripts in `scripts/`. It also runs `scripts/check-docs.py`, which fails when a setting, reserved code or sitemap page in the code is missing from the docs (see [Documentation](documentation.md)).
3. Fails if the EF model has changed without a migration.
4. Type-checks, tests and builds the web UI, checks npm licenses, and fails on high or critical npm advisories (`scripts/check-npm-audit.mjs`, which prints any advisory it accepts because it has no fix and can't reach shipped code).
5. Builds the Docker image for every change and smoke-tests it through `docker-compose.yml`. It also builds the ARM64 image and runs it under emulation against the same database.
6. Pushes the image to GitHub Container Registry for amd64 and ARM64, only from `main` and version tags, and only after the smoke tests pass. The build and smoke-test jobs never hold push permission. Actions are pinned to commit SHAs and the Docker base images to digests, so a moved tag can't change what runs or ships.

## The docs workflow

[`.github/workflows/docs.yml`](https://github.com/goldi0002/ovi/blob/main/.github/workflows/docs.yml) runs when `docs/`, `mkdocs.yml` or the docs tooling change. It builds the site with `mkdocs build --strict` (a broken link or a page missing from the nav fails it) and, only from `main`, publishes it to the `gh-pages` branch for GitHub Pages. Only the publishing job holds write permission. The build tools are pinned in `docs-requirements.txt`.

## Image tags

| Tag | Points at |
|---|---|
| `1`, `1.2`, `1.2.3` | Releases. `1` follows every 1.x release; `docker-compose.yml` uses it |
| `latest` | The newest release (never a pre-release) |
| `edge` | The newest commit on `main`, untested by a release |
| `sha-<short commit>` | One exact build |

```bash
docker pull ghcr.io/goldi0002/ovi:1
```

## Making a release

1. In `docs/CHANGELOG.md`, rename `## Unreleased` to `## 1.2.3 — YYYY-MM-DD` and start a new, empty `## Unreleased` above it. Use [semantic versioning](https://semver.org): a major version for changes self-hosters must act on.
2. Merge that, then tag the commit on `main` and push the tag:

   ```bash
   git tag v1.2.3 && git push origin v1.2.3
   ```

   Or create the release on GitHub's **Releases** page with a new `v1.2.3` tag on `main`: that creates the tag too, and CI fills in the release's title and notes.

CI then runs every check, publishes the image tags above, and creates the GitHub Release with that version's changelog section as its notes. If the changelog has no section for the version, CI fails before anything is published. A tag with a suffix, such as `v1.3.0-rc.1`, becomes a pre-release: it gets its own tag but doesn't move `1`, `1.3` or `latest`.
