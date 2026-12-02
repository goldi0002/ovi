# Database (Neon)

The production database is the `production` branch of a Neon project. Neon's config lives in [`neon.ts`](https://github.com/goldi0002/ovi/blob/main/neon.ts); `neon deploy` applies it and pulls the branch's variables into `.env.local`.

- `DATABASE_URL`: the **pooled** endpoint, used for app traffic.
- `DATABASE_URL_UNPOOLED`: the **direct** endpoint, used only to run EF Core migrations at startup, as Neon recommends for schema changes.

Both accept Neon's `postgresql://…?sslmode=require&channel_binding=require` URLs. To browse the data, use the Neon Console's **Tables** or **SQL Editor**, or any Postgres client with the connection string.
