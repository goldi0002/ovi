# Deploy to Render

[`render.yaml`](https://github.com/goldi0002/ovi/blob/main/render.yaml) is a [Render Blueprint](https://render.com/docs/blueprint-spec) for one Docker web service:
- It builds from the `Dockerfile` and runs on Render's **free plan**.
- It uses the `/health` check, and stores data in Neon Postgres.
- It deploys new commits on `main` only after their GitHub checks (CI) pass.

One-time setup:

1. In the [Render dashboard](https://dashboard.render.com), choose **New → Blueprint** and connect this repository. Render reads `render.yaml` and creates the `ovi` service.
2. Render asks for `DATABASE_URL` and `DATABASE_URL_UNPOOLED`. Copy them from `neon env pull` (`.env.local`) or the Neon Console's **Connect** dialog: the pooled string (host ends in `-pooler`) for `DATABASE_URL`, the direct one for `DATABASE_URL_UNPOOLED`. For a service created before these were added, set them in the service's **Environment** tab.
3. Render generates a random `Auth__ApiKey`. Copy it from the service's **Environment** tab. This is the admin key: it sees and manages every link.
4. Turn on sign-in (see [Sign-in with Google and GitHub](sign-in.md#sign-in-with-google-and-github)). Without it, the site still works, but only for anonymous links and the admin.
5. The service is live at its `https://<name>.onrender.com` URL. Short URLs use that address automatically through `RENDER_EXTERNAL_URL`. To use a custom domain, add it in Render and set `App__PublicBaseUrl` to it. If you add both `example.com` and `www.example.com`, make the one in `App__PublicBaseUrl` the main domain: Render redirects the other one to it, so the wrong way round adds a redirect to every short link.

On the free plan a service sleeps after about 15 minutes without traffic, and the next request takes up to a minute to wake it. To avoid that, `render.yaml` turns on `KeepAlive__Enabled`: a background service pings the app's own public URL (`/health/live`) every 10 minutes, through Render's proxy, so it never goes idle. That keeps one instance up all month, about 744 of the workspace's 750 free instance hours, so turn it off if you run other free services. `/health/live` doesn't touch the database, so the pings don't keep Neon awake. Links are kept in Neon, so they survive restarts and deploys.
