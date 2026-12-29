# Testing

Every behaviour change comes with tests, and a test is never skipped, deleted or weakened to get green. Both halves of the project have their own suite, and CI runs both on every pull request.

| Suite | Tools | Size | Run it |
|---|---|---|---|
| Backend (`tests/Ovi.Api.Tests`) | MSTest, `WebApplicationFactory`, Testcontainers (real Postgres) | 887 tests (13 of them run the CLI against the real API) | `dotnet test` |
| Command line (`tests/Ovi.Cli.Tests`) | MSTest with a fake HTTP server, no Docker | 92 tests | `dotnet test tests/Ovi.Cli.Tests` |
| Web UI (`web/tests`) | Vitest, Testing Library, jsdom | 387 tests in 34 files | `cd web && npm test` |

## Backend

The tests drive the real app in memory and talk to a real Postgres started with [Testcontainers](https://dotnet.testcontainers.org), so **Docker must be running**. In a cloud container, start it with `dockerd > /tmp/dockerd.log 2>&1 &`.

- Each test gets its own database and a controllable clock (`FakeTimeProvider`), so expiry, rate limits and click windows are tested without waiting.
- `OviApiFactory` starts the app. `CreateAuthedClient()` sends the admin key, `CreateUserClientAsync()` is signed in as a user with the session cookie and the `X-Ovi-Request` header, and `CreateUnauthedClient()` is anonymous.
- Google Safe Browsing is faked (`FakeSafeBrowsing`), so no test can reach the network.
- Sign-in is exercised two ways: the test-only `/test-only/login` route for the many tests that just need a user, and `OAuthSignInTests`, which runs the real OAuth handshake against a fake provider (state, token exchange, GitHub's primary verified email, Google's `email_verified`, cancelled and suspended sign-ins).

| Area | Files |
|---|---|
| Links: create, edit, delete, list, search, redirect, QR | `LinkApiTests`, `LinkSearchAndEditTests`, `RedirectCacheTests`, `DeadLinkPageTests` |
| Bulk create | `BulkLinkTests`, `BulkLinkEdgeTests`, `BulkItemsTests` |
| Stats and click recording | `StatsTests`, `FloodGuardTests` |
| Accounts: sign-in, sessions, profile | `AccountTests`, `OAuthSignInTests`, `JoinedAccountTests`, `AccountDataTests` |
| API keys | `ApiKeyTests` |
| Link in bio | `BioTests` |
| Admin and reports | `AdminTests`, `ReportTests` |
| Safe Browsing | `SafeBrowsingTests`, `SafeBrowsingAttributeTests` |
| Security and hardening (headers, CSRF, rate limits, validation) | `HardeningTests`, `SecurityFixTests` |
| Web UI serving, sitemap, robots | `WebUiTests` |
| Share cards, page titles, `HEAD` requests | `SharingTests` |
| Deployment (public URL, Swagger, keep-alive, database URLs) | `DeploymentTests`, `KeepAliveTests`, `DatabaseConfigTests` |
| Docs match the code | `DocsTests` (see [Documentation](documentation.md)) |

A test needs no setup beyond Docker. If your machine sets `SafeBrowsing__ApiKey` (the cloud environment does), the tests are unaffected: a test that wants no key says so explicitly.

## Web UI

Component and page tests with Testing Library. They mock the API client, so they need neither the API nor a browser. A page's tests cover what a person sees and does: loading, empty and error states, validation messages and the happy path.

## Web UI

The tests live in `web/tests`, apart from the code in `web/src`. The folders inside mirror `src`, so the tests for `src/pages/AdminPage.tsx` are in `tests/pages/AdminPage.test.tsx`; a test that covers several files, or the whole app, sits at the top of `tests/`.

```text
web/
  src/                 the app
  tests/
    support/
      setup.ts         loaded before every test file (jest-dom, cleanup, storage reset)
      fakeApi.ts       a fake HTTP API and sample data: link(), adminUser(), fakeApi()
    components/        tests for src/components
    pages/             tests for src/pages
    *.test.ts(x)       tests for src/*.ts, the whole app (App, pwa, theme) and files outside src (seo, layout)
```

- Name a test file after what it covers, ending in `.test.ts` or `.test.tsx`. Vitest only runs `tests/**/*.test.{ts,tsx}`.
- Import the code under test with the `@` alias, which means `src`: `import { App } from "@/App"`. Import test helpers relatively: `import { fakeApi } from "../support/fakeApi"`. The alias is set in `vite.config.ts` and `tsconfig.json`, which must stay in step.
- Nothing in `src` is a test or a test helper, so the production build contains no test code.
- `pwa.test.tsx`, `seo.test.ts` and `layout.test.ts` read files that aren't TypeScript (`index.html`, `public/`, `src/styles.css`) to check that the PWA files, the SEO tags and the layout CSS stay consistent.

## Coverage

```bash
# Backend: writes TestResults/<id>/coverage.cobertura.xml (CI uploads it with the test results)
dotnet test --collect:"XPlat Code Coverage" --results-directory TestResults

# Web UI: prints a summary and writes an HTML report to web/coverage
cd web && npm run coverage
```

At the time of writing:

| | Lines | Branches |
|---|---|---|
| Backend, hand-written code (generated code and migrations left out) | 97% | n/a |
| Backend, as the tool reports it (generated code included) | 92% | 81% |
| Web UI | 92% | 82% |

What is deliberately not covered:

- `Data/DesignTimeDbContextFactory.cs` runs only for `dotnet ef`, and CI exercises it with the migrations check.
- The loop in `ClickRetentionService` is a six-hourly timer. What it calls, `PruneAsync`, is tested directly.
- `web/src/main.tsx` is the entry point that mounts the app.

Coverage finds code that no test runs, not tests that check too little. Read the tests for a change as well as the number.

## Before you push

```bash
dotnet build && dotnet test
dotnet ef migrations has-pending-model-changes --project src/Ovi.Api   # must say "No changes"
cd web && npm ci && npm run typecheck && npm run build && npm test
python3 scripts/check-packages.py
python3 -m unittest discover -s scripts -p 'test_*.py'
python3 scripts/check-docs.py
```
