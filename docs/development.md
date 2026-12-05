# Development

## Run locally

```bash
dotnet tool restore                      # installs dotnet-ef locally
docker run -d --name ovi-pg -p 5432:5432 -e POSTGRES_PASSWORD=postgres -e POSTGRES_DB=ovi postgres:17-alpine
ASPNETCORE_ENVIRONMENT=Development dotnet run --project src/Ovi.Api --urls http://localhost:5080
```

Development connects to that local Postgres by default (`ConnectionStrings:Default` in `appsettings.Development.json`). To use a Neon branch instead, export its variables first:

```bash
neon env pull                            # writes DATABASE_URL etc. to .env.local (git-ignored)
set -a; source .env.local; set +a
```

Swagger UI: http://localhost:5080/swagger. Click **Authorize** and enter `dev-key-change-me`.

The schema is created and migrated automatically on startup.

## Web UI

A React app in [`web/`](https://github.com/goldi0002/ovi/tree/main/web) (Vite, TypeScript, Tailwind CSS, Lucide icons). Develop it with hot reload while the API runs on `:5080` (see above). Vite proxies `/api` calls to it:

```bash
cd web
npm ci
npm run dev          # http://localhost:5173
npm test             # Vitest + Testing Library (the tests are in web/tests)
npm run build        # type-checks, then builds into src/Ovi.Api/wwwroot
```

After `npm run build`, the API serves the UI at http://localhost:5080/. The Docker image builds it automatically. `index.html` is sent with a strict Content-Security-Policy and `no-cache`, and the hashed files in `/assets` are cached for a year. Every response, from the API too, carries `X-Content-Type-Options: nosniff`, `X-Frame-Options: DENY`, `Referrer-Policy: strict-origin-when-cross-origin`, `Cross-Origin-Opener-Policy: same-origin` and a `Permissions-Policy` that turns off the camera, microphone, location, payments, USB and the Topics API; there is no `Server` header. There is deliberately no `Cross-Origin-Resource-Policy`, so QR code images can be shown on other sites.

## Database migrations

The schema is managed with EF Core migrations in `src/Ovi.Api/Data/Migrations`. After changing the model:

```bash
dotnet ef migrations add <Name> --project src/Ovi.Api -o Data/Migrations
```

## Test

```bash
dotnet test                       # backend; needs Docker
cd web && npm test                # web UI
```

How the tests are built, what they cover and how to measure coverage is in [Testing](testing.md). Before you open a pull request, also run the checks in [CI and releases](ci-releases.md) and, if you changed behaviour, update the docs ([Documentation](documentation.md)).
