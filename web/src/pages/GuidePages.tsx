import { type ReactNode, useState } from "react";
import type { Link, OviApi } from "../api";
import { BulkResult } from "../components/BulkResult";
import { CopyButton } from "../components/CopyButton";
import { LinkResult } from "../components/LinkResult";
import { SignInNote } from "../components/SignInNote";
import { ShortenCard } from "../components/ShortenCard";
import { AppLink, PAGES } from "../router";
import { button, card, container, focusRing } from "../ui";
import { LegalLinks } from "./LegalPage";
import { usePageTitle } from "./common";

/** The project's home, for people who want the source code or to run their own copy. */
export const SOURCE_URL = "https://github.com/goldi0002/ovi";
const DOCS_URL = "https://goldi0002.github.io/ovi/";

const linkClass = `rounded font-medium text-accent-text underline-offset-2 hover:underline ${focusRing}`;

/** Links from the home page and the guides to each other, and to the source. */
export function MoreLinks({ className = "" }: { className?: string }) {
  const cls = `rounded hover:text-ink hover:underline underline-offset-2 ${focusRing}`;
  return (
    <nav aria-label="More" className={`flex flex-wrap gap-x-4 gap-y-1 text-[0.8125rem] text-muted ${className}`}>
      <AppLink className={cls} href={PAGES.qrCodeGenerator}>
        QR code generator
      </AppLink>
      <AppLink className={cls} href={PAGES.utmBuilder}>
        UTM link builder
      </AppLink>
      <AppLink className={cls} href={PAGES.bulkShortener}>
        Bulk URL shortener
      </AppLink>
      <AppLink className={cls} href={PAGES.selfHost}>
        Self-host Ovi
      </AppLink>
      <AppLink className={cls} href={PAGES.bitlyAlternative}>
        Bitly alternative
      </AppLink>
      <AppLink className={cls} href={PAGES.apiDocs}>
        API
      </AppLink>
      <a className={cls} href={SOURCE_URL} target="_blank" rel="noopener noreferrer">
        Source code
      </a>
    </nav>
  );
}

function Guide({ title, intro, children }: { title: string; intro: string; children: ReactNode }) {
  return (
    <main className={`${container} flex-1 py-10 sm:py-16`}>
      <article className="mx-auto max-w-3xl">
        <h1 className="text-[2rem] leading-[1.06] font-bold tracking-[-0.03em] text-balance font-stretch-[114%] sm:text-[3rem]">{title}</h1>
        <p className="mt-4 text-base leading-relaxed text-pretty text-muted sm:text-lg">{intro}</p>
        {children}
        <MoreLinks className="mt-12 border-t border-line pt-5" />
        <LegalLinks className="mt-2" />
      </article>
    </main>
  );
}

function Section({ title, children }: { title: string; children: ReactNode }) {
  return (
    <section className="mt-10">
      <h2 className="text-xl font-bold tracking-[-0.02em]">{title}</h2>
      <div className="mt-2 grid max-w-[70ch] gap-3 text-base leading-relaxed text-muted [&_strong]:font-semibold [&_strong]:text-ink">{children}</div>
    </section>
  );
}

function Code({ children }: { children: string }) {
  return (
    <div className="relative">
      <pre className="overflow-x-auto rounded-xl bg-subtle p-4 pr-14 text-[0.8125rem] leading-relaxed text-ink sm:p-5 sm:pr-16">
        <code>{children}</code>
      </pre>
      <CopyButton iconOnly text={children} label="Copy" ariaLabel="Copy this code" className="absolute top-2 right-2 bg-subtle" />
    </div>
  );
}

/* ---------- QR code generator ---------- */

interface QrProps {
  api: OviApi;
  signedIn: boolean;
  anonymousLinkDays: number;
  onLogIn: () => void;
  onUnauthorized: () => void;
}

/** A page that answers "free QR code generator", with the working tool on it. */
export function QrCodeGeneratorPage({ api, signedIn, anonymousLinkDays, onLogIn, onUnauthorized }: QrProps) {
  usePageTitle("Free QR code generator");
  const [created, setCreated] = useState<Link | null>(null);

  return (
    <Guide
      title="Free QR code generator"
      intro="Paste a URL and get a QR code you can download as a PNG, in a second, without an account. Then style it with your colours and logo and download an SVG. The code points to a short link, so it stays simple to scan."
    >
      <div className="mt-8 grid gap-4">
        <section className={`${card} p-4 sm:p-6`} aria-label="Make a QR code">
          <ShortenCard
            api={api}
            signedIn={signedIn}
            ready
            anonymousLinkDays={anonymousLinkDays}
            onLogIn={onLogIn}
            onCreated={setCreated}
            onBulkCreated={() => undefined}
            onUnauthorized={onUnauthorized}
          />
        </section>
        {created && <LinkResult link={created} signedIn={signedIn} onDismiss={() => setCreated(null)} />}
        {created && !signedIn && <SignInNote anonymousLinkDays={anonymousLinkDays} onLogIn={onLogIn} />}
      </div>

      <Section title="How it works">
        <ol className="grid list-decimal gap-1.5 pl-5">
          <li>Paste the web address you want people to reach and press <strong>Shorten URL</strong>.</li>
          <li>Press <strong>QR code</strong> next to the new short link to download the PNG, or <strong>Style QR</strong> to pick colours, a size and a centre logo, and download an SVG or PNG.</li>
          <li>Print it, put it on a slide, or share the image. Anyone who scans it lands on your page.</li>
        </ol>
      </Section>

      <Section title="Why the QR code points to a short link">
        <p>
          A long URL makes a dense QR code that is harder to scan from a distance or on small print. A short link makes a sparser code that scans reliably.
        </p>
        <p>
          It also gives you control later. After you <button type="button" className={linkClass} onClick={onLogIn}>sign in</button>, you can change where a link goes
          without reprinting the code, and see how many times it was opened. Every scan counts as a click.
        </p>
      </Section>

      <Section title="Before you print one">
        <p>
          Links made without an account expire after <strong>{anonymousLinkDays} days</strong>, and then so does the QR code. For anything printed, sign in
          with Google or GitHub and leave the expiry empty so the link keeps working.
        </p>
      </Section>

      <Section title="Free, and private">
        <p>
          No sign-up for a quick code, no watermark, no limit on scans. Click stats store only the time, the referring site, a device type and a browser type:
          no IP addresses. Ovi is open source, and you can <AppLink className={linkClass} href={PAGES.selfHost}>run your own copy</AppLink>.
        </p>
      </Section>
    </Guide>
  );
}

/* ---------- Bulk shortening ---------- */

const CSV_EXAMPLE = `url,code,expires_at
https://example.com/spring-menu,spring-menu,
https://example.com/tickets,,2030-01-31`;

/** A page that answers "bulk URL shortener", with the working form on it. Bulk shortening needs an account, and the page says so. */
export function BulkShortenerPage({ api, signedIn, anonymousLinkDays, onLogIn, onUnauthorized }: QrProps) {
  usePageTitle("Bulk URL shortener");
  const [created, setCreated] = useState<Link | null>(null);
  const [batch, setBatch] = useState<Link[] | null>(null);

  return (
    <Guide
      title="Bulk URL shortener"
      intro="Paste up to 25 URLs, one per line, and get all the short links at once. Copy them together or download a CSV. It's free, and needs a sign-in with Google or GitHub."
    >
      <div className="mt-8 grid gap-4">
        <section className={`${card} p-4 sm:p-6`} aria-label="Shorten many links">
          <ShortenCard
            api={api}
            signedIn={signedIn}
            ready
            startWithMany
            anonymousLinkDays={anonymousLinkDays}
            onLogIn={onLogIn}
            onCreated={setCreated}
            onBulkCreated={setBatch}
            onUnauthorized={onUnauthorized}
          />
        </section>
        {batch && <BulkResult links={batch} onDismiss={() => setBatch(null)} />}
        {created && <LinkResult link={created} signedIn={signedIn} onDismiss={() => setCreated(null)} />}
      </div>

      <Section title="How it works">
        <ol className="grid list-decimal gap-1.5 pl-5">
          <li>Sign in, then paste your list with one URL on each line, or choose a CSV file.</li>
          <li>Shorten them all in one go. If any line is wrong, nothing is created and each problem is listed by line number.</li>
          <li>Press <strong>Copy all</strong>, or download a CSV with each URL, short link, code and expiry date.</li>
        </ol>
      </Section>

      <Section title="Upload a CSV">
        <p>Start the file with a header line to choose a code or an expiry date for each link. Leave a cell empty for a random code or no expiry.</p>
        <Code>{CSV_EXAMPLE}</Code>
      </Section>

      <Section title="Limits">
        <p>
          A batch holds <strong>25 links at most</strong>. For a longer list, send it in parts; each link counts towards the rate limit. Links made in bulk don&apos;t
          expire unless you set a date.
        </p>
        <p>
          To shorten from a script, use the <AppLink className={linkClass} href={PAGES.apiDocs}>API</AppLink> with a personal key, or{" "}
          <AppLink className={linkClass} href={PAGES.selfHost}>run your own copy</AppLink>.
        </p>
      </Section>
    </Guide>
  );
}

/* ---------- Self-hosting ---------- */

const COMPOSE = `curl -O https://raw.githubusercontent.com/goldi0002/ovi/main/docker-compose.yml
curl -o .env https://raw.githubusercontent.com/goldi0002/ovi/main/.env.example
# Edit .env: set OVI_PUBLIC_URL, OVI_API_KEY and POSTGRES_PASSWORD
docker compose up -d`;

const CADDY = `links.example.com {
    reverse_proxy localhost:8080
}`;

const NGINX = `location / {
    proxy_pass http://127.0.0.1:8080;
    proxy_set_header Host $host;
    proxy_set_header X-Forwarded-Host $host;
    proxy_set_header X-Forwarded-Proto $scheme;
    proxy_set_header X-Forwarded-For $proxy_add_x_forwarded_for;
}`;

const TRUST_PROXY = `ReverseProxy__KnownNetworks__0: 172.16.0.0/12`;

const MAINTENANCE = `# Upgrade (database migrations run on start)
docker compose pull && docker compose up -d

# Follow the logs
docker compose logs -f ovi

# Back up the database
docker compose exec -T db pg_dump -U ovi ovi > ovi-backup.sql`;

/** A page for people looking for a self-hosted URL shortener. */
export function SelfHostPage() {
  usePageTitle("Self-host a URL shortener with Docker Compose");
  return (
    <Guide
      title="Self-host a URL shortener"
      intro="Ovi is a free, open-source URL shortener with analytics. Run it on your own server with Docker Compose: the app and a Postgres database, with short links, QR codes and click stats that don't track people."
    >
      <div className="mt-8 flex flex-wrap gap-2">
        <a className={button("primary", "md")} href={`${DOCS_URL}self-host/`} target="_blank" rel="noopener noreferrer">
          Read the setup guide
        </a>
        <a className={button("default", "md")} href={SOURCE_URL} target="_blank" rel="noopener noreferrer">
          View the source on GitHub
        </a>
      </div>

      <Section title="What you get">
        <ul className="grid list-disc gap-1.5 pl-5">
          <li>Short links with random or custom codes, and expiry dates.</li>
          <li>A QR code for every link.</li>
          <li>Click stats by day, referrer, device and browser. No IP addresses and no full user agents are stored.</li>
          <li>Bulk shortening, sign-in with Google or GitHub, an admin dashboard and abuse reporting.</li>
          <li>One stateless container. All data is in Postgres, and migrations run on start. It runs on amd64 and ARM64, including a Raspberry Pi 4 or 5.</li>
        </ul>
      </Section>

      <Section title="Run it in about two minutes">
        <p>You need Docker. Download the compose file and the example settings, fill in three values, and start it:</p>
        <Code>{COMPOSE}</Code>
        <ul className="grid list-disc gap-1.5 pl-5">
          <li><code>OVI_PUBLIC_URL</code>: the address people use. Short links and QR codes are built from it.</li>
          <li><code>OVI_API_KEY</code>: the admin key, at least 32 characters. Make one with <code>openssl rand -hex 32</code>.</li>
          <li><code>POSTGRES_PASSWORD</code>: letters and digits only. Make one with <code>openssl rand -hex 24</code>.</li>
        </ul>
        <p>
          Ovi is then on <strong>http://localhost:8080</strong>.
        </p>
      </Section>

      <Section title="Put it on your own domain">
        <p>
          For a public site, put a reverse proxy with TLS in front. With Caddy, which fetches the certificate for you, this is the whole config. Then set{" "}
          <code>OVI_PUBLIC_URL</code> to that address.
        </p>
        <Code>{CADDY}</Code>
        <p>With nginx, inside the server block that has your certificate:</p>
        <Code>{NGINX}</Code>
        <p>
          Then tell Ovi to trust the proxy, or every visitor shares one rate limit. With the proxy on the same machine as the compose project, add this under the
          app&apos;s <code>environment</code> in <code>docker-compose.yml</code>:
        </p>
        <Code>{TRUST_PROXY}</Code>
      </Section>

      <Section title="Upgrade, logs and backups">
        <Code>{MAINTENANCE}</Code>
      </Section>

      <Section title="Other ways to run it">
        <p>
          Ovi also deploys to Render on the free plan with a Neon Postgres database, or from the plain Docker image with your own database. Both are in the{" "}
          <a className={linkClass} href={`${SOURCE_URL}#readme`} target="_blank" rel="noopener noreferrer">
            README
          </a>
          .
        </p>
      </Section>

      <Section title="Licence">
        <p>
          Ovi is released under the AGPL-3.0. You can run, change and share it. If you run a changed version as a service for others, you must offer them its source
          code. Want to try it first? <AppLink className={linkClass} href={PAGES.home}>Shorten a link here</AppLink>.
        </p>
      </Section>
    </Guide>
  );
}

/* ---------- UTM link builder ---------- */

/** A page that answers "UTM link builder", with the working tool (the create card's campaign tags) on it. */
export function UtmBuilderPage({ api, signedIn, anonymousLinkDays, onLogIn, onUnauthorized }: QrProps) {
  usePageTitle("UTM link builder");
  const [created, setCreated] = useState<Link | null>(null);

  return (
    <Guide
      title="Free UTM link builder"
      intro="Tag a URL with its campaign source, medium and name, then shorten it and get a QR code, in one step and without an account. Your analytics can then tell which post, email or poster sent each visit."
    >
      <div className="mt-8 grid gap-4">
        <section className={`${card} p-4 sm:p-5`} aria-label="Build a tagged link">
          <ShortenCard
            openCampaignTags
            api={api}
            signedIn={signedIn}
            ready
            anonymousLinkDays={anonymousLinkDays}
            onLogIn={onLogIn}
            onCreated={setCreated}
            onBulkCreated={() => undefined}
            onUnauthorized={onUnauthorized}
          />
        </section>
        {created && <LinkResult link={created} signedIn={signedIn} onDismiss={() => setCreated(null)} />}
        {created && !signedIn && <SignInNote anonymousLinkDays={anonymousLinkDays} onLogIn={onLogIn} />}
      </div>

      <Section title="How to use it">
        <ol className="grid list-decimal gap-1.5 pl-5">
          <li>Paste the page you want people to reach.</li>
          <li>Under <strong>Campaign tags</strong>, fill in the source (where the link is posted) and, if you like, the medium, campaign, term and content.</li>
          <li>Check the <strong>Will shorten</strong> preview, then press <strong>Shorten URL</strong>. The short link opens your tagged address.</li>
        </ol>
      </Section>

      <Section title="What the tags mean">
        <ul className="grid list-disc gap-1.5 pl-5">
          <li><strong>utm_source</strong>: who sent the visit, such as <code>newsletter</code> or <code>twitter</code>.</li>
          <li><strong>utm_medium</strong>: the kind of channel, such as <code>email</code>, <code>social</code> or <code>print</code>.</li>
          <li><strong>utm_campaign</strong>: the name of the campaign, such as <code>spring-sale</code>.</li>
          <li><strong>utm_term</strong> and <strong>utm_content</strong>: optional, for a paid keyword or to tell two links in one message apart.</li>
        </ul>
        <p>Use lower case and the same spelling every time. <code>Email</code> and <code>email</code> show up as two different channels in most analytics tools.</p>
      </Section>

      <Section title="Why shorten a tagged link">
        <p>
          Tags make a URL long and ugly. A short link hides them in a post or a message, and its QR code is simpler to scan, which matters on print.
          Existing parts of your address, such as other query values or a <code>#section</code>, are kept as they are.
        </p>
        <p>
          Ovi also counts clicks on the short link itself, without storing IP addresses, so you can compare it with what your own analytics report. Want to keep the
          link for good? <button type="button" className={linkClass} onClick={onLogIn}>Sign in</button>, because links made without an account expire after {anonymousLinkDays} days.
        </p>
      </Section>
    </Guide>
  );
}

/* ---------- Bitly alternative ---------- */

/** Feature, Ovi, Bitly Free. Bitly's column is what its pricing page said on the date shown under the table. */
const COMPARISON = [
  ["Short links", "No monthly plan limit (rate limits apply)", "5 a month"],
  ["QR codes", "One for every link", "2 a month"],
  ["Ads", "None", "Yes"],
  ["Click history", "Up to 90 days, with a sign-in", "Not included"],
  ["Source code", "Open source (AGPL-3.0)", "None listed"],
  ["Self-hosting", "Yes, with Docker", "None listed"],
];

/** An honest comparison page for people looking for an alternative to a hosted shortener. */
export function BitlyAlternativePage() {
  usePageTitle("An open-source Bitly alternative");
  return (
    <Guide
      title="A Bitly alternative that doesn't track your visitors"
      intro="Ovi makes short links with QR codes and click stats, like the hosted services do. The differences: it is open source, you can run your own copy, and a click records no IP address."
    >
      <div className="mt-8 flex flex-wrap gap-2">
        <AppLink className={button("primary", "md")} href={PAGES.home}>
          Shorten a link, no account
        </AppLink>
        <AppLink className={button("default", "md")} href={PAGES.selfHost}>
          Run your own copy
        </AppLink>
      </div>

      <Section title="No sign-up, no ads">
        <p>
          Paste a URL and you have a short link and its QR code, <strong>without an account</strong>. Ovi shows <strong>no ads</strong>: a short link sends the visitor
          straight to your page. Links made without an account expire (after 30 days by default), and click stats need a sign-in.
        </p>
      </Section>

      <Section title="Open source, and yours to run">
        <p>
          The whole of Ovi is on <a className={linkClass} href={SOURCE_URL} target="_blank" rel="noopener noreferrer">GitHub</a> under the AGPL-3.0. Use getovi.link,
          or <AppLink className={linkClass} href={PAGES.selfHost}>run it on your own server and domain</AppLink>.
        </p>
      </Section>

      <Section title="Ovi and Bitly's free plan">
        <div className="overflow-x-auto">
          <table className="w-full text-left text-sm [&_td]:border-t [&_td]:border-line [&_td]:py-2 [&_td]:pr-4 [&_td]:align-top [&_th]:py-2 [&_th]:pr-4 [&_th]:align-top [&_th]:text-ink">
            <thead>
              <tr>
                <th scope="col"><span className="sr-only">Feature</span></th>
                <th scope="col">Ovi on getovi.link</th>
                <th scope="col">Bitly Free</th>
              </tr>
            </thead>
            <tbody>
              {COMPARISON.map(([feature, ovi, bitly]) => (
                <tr key={feature}>
                  <th scope="row" className="border-t border-line font-medium">{feature}</th>
                  <td>{ovi}</td>
                  <td>{bitly}</td>
                </tr>
              ))}
            </tbody>
          </table>
        </div>
        <p className="text-sm">
          Bitly&apos;s figures are from its{" "}
          <a className={linkClass} href="https://bitly.com/pages/pricing" target="_blank" rel="noopener noreferrer nofollow">pricing page</a>, read on 2 January 2027. Plans
          change, so check there. Paid Bitly plans offer more. Bitly is a trademark of its owner; Ovi is not affiliated with it.
        </p>
      </Section>

      <Section title="What Ovi does">
        <ul className="grid list-disc gap-1.5 pl-5">
          <li>Short links with random or custom codes, and expiry dates. Making one needs no account.</li>
          <li>A QR code for every link, which you can restyle with your colours and a logo.</li>
          <li>Click stats by day, referrer, device and browser. A click stores only the time, the referring site, a device type and a browser type.</li>
          <li>Campaign (UTM) tags, bulk shortening from a list, and an export of your stats as CSV.</li>
          <li>Free, with no advertising and no tracking pixels. The source is on GitHub under the AGPL-3.0.</li>
        </ul>
      </Section>

      <Section title="Where it is different">
        <ul className="grid list-disc gap-1.5 pl-5">
          <li><strong>You can own it.</strong> Run it on your server with Docker Compose and your links, your domain and your data stay with you.</li>
          <li><strong>Less data about clickers.</strong> There is no IP address, no full user agent and no cookie on a redirect.</li>
          <li><strong>Simple.</strong> One container and one Postgres database. There are no plans and no upgrade prompts.</li>
        </ul>
      </Section>

      <Section title="Where a hosted service may suit you better">
        <p>Ovi is a young, small project, so be clear about what it does not have:</p>
        <ul className="grid list-disc gap-1.5 pl-5">
          <li>No teams, roles or shared workspaces: accounts are individual.</li>
          <li>No custom domain per account on the hosted site. To use your own domain, run your own copy.</li>
          <li>No click location (country or city) and no integrations with other tools.</li>
          <li>Links made without an account expire (after 30 days by default). Sign in to keep them.</li>
        </ul>
        <p>
          If you need those, a hosted commercial service is the right tool. If you want short links you control, with stats that respect the people who click, try Ovi
          on <AppLink className={linkClass} href={PAGES.home}>the home page</AppLink> or read how to <AppLink className={linkClass} href={PAGES.selfHost}>self-host it</AppLink>.
        </p>
      </Section>
    </Guide>
  );
}

/* ---------- API ---------- */

/** The HTTP API for developers: how to get a personal key and every call, with curl examples. */
export function ApiDocsPage({ signedIn, onLogIn }: { signedIn: boolean; onLogIn: () => void }) {
  usePageTitle("URL shortener API");
  // Examples use the address this page is served from, so a self-hosted copy shows its own.
  const base = window.location.origin;
  return (
    <Guide
      title="A free URL shortener API"
      intro="Everything the Ovi website does works over HTTP, with JSON in and out. Make a personal API key, send it in a header, and script your own links from a shell, a CI job or an app."
    >
      <div className="mt-8 flex flex-wrap gap-2">
        {signedIn ? (
          <AppLink className={button("primary", "md")} href={PAGES.profile}>
            Make an API key
          </AppLink>
        ) : (
          <button type="button" className={button("primary", "md")} onClick={onLogIn}>
            Sign in to make an API key
          </button>
        )}
        <a className={button("default", "md")} href={`${SOURCE_URL}#readme`} target="_blank" rel="noopener noreferrer">
          Read the README
        </a>
      </div>

      <Section title="Get a key">
        <p>
          Sign in with Google or GitHub, open your <AppLink className={linkClass} href={PAGES.profile}>profile</AppLink> and choose <strong>Create key</strong>. The key is shown
          once, so copy it then. An account can have up to five keys, and you can revoke one at any time: it stops working on its very next request.
        </p>
        <p>
          Send the key in the <code>X-Api-Key</code> header. A key acts as you, for your own links only: it can&apos;t see anyone else&apos;s links, and it can&apos;t make or revoke
          keys. Keep it secret like a password.
        </p>
        <Code>{`export OVI_KEY=ovi_your_key_here`}</Code>
      </Section>

      <Section title="Shorten a link">
        <p>
          Only <code>url</code> is needed. You can also send <code>customCode</code> (3 to 32 letters, digits, <code>-</code> or <code>_</code>), <code>expiresAt</code> (a time
          with an offset), <code>maxClicks</code> (1 to 1,000,000; 1 makes a one-time link) and <code>tags</code> (up to 10 labels such as <code>"work"</code>). Without an expiry, a link made with a key never expires.
        </p>
        <Code>{`curl -X POST ${base}/api/links \\
  -H "X-Api-Key: $OVI_KEY" -H "Content-Type: application/json" \\
  -d '{"url": "https://example.com/a/very/long/path", "customCode": "docs"}'`}</Code>
        <p>The answer has the short link and its QR code:</p>
        <Code>{`{
  "code": "docs",
  "shortUrl": "${base}/docs",
  "qrCodeUrl": "${base}/docs/qr",
  "url": "https://example.com/a/very/long/path",
  "clicks": 0,
  "createdAt": "2026-11-30T12:00:00Z",
  "lastClickedAt": null,
  "expiresAt": null,
  "maxClicks": null,
  "usesLeft": null,
  "hasPassword": false,
  "tags": []
}`}</Code>
        <p>
          To shorten up to 25 URLs in one request, <code>POST /api/links/bulk</code> with <code>{`{"urls": ["https://…", "https://…"]}`}</code>.
        </p>
      </Section>

      <Section title="List, read and measure">
        <Code>{`# Your links, newest first. Optional: q, status (all|active|expired), sort (newest|clicks|expiring), tag, page, pageSize
curl "${base}/api/links?q=docs&sort=clicks" -H "X-Api-Key: $OVI_KEY"

# One link
curl ${base}/api/links/docs -H "X-Api-Key: $OVI_KEY"

# Clicks per day, top referrers, devices and browsers (days: 1 to 365, default 30)
curl "${base}/api/links/docs/stats?days=7" -H "X-Api-Key: $OVI_KEY"

# The QR code, as a PNG (no key needed)
curl -o docs.png ${base}/docs/qr`}</Code>
        <p>Stats never include IP addresses or full user agents: Ovi doesn&apos;t store them.</p>
      </Section>

      <Section title="Change or delete a link">
        <p>
          The code never changes. You can change where it goes or when it expires; leave a field out to keep it, or send <code>{`"clearExpiry": true`}</code> to remove the expiry and <code>{`"clearMaxClicks": true`}</code> to remove a click limit.
        </p>
        <Code>{`curl -X PATCH ${base}/api/links/docs \\
  -H "X-Api-Key: $OVI_KEY" -H "Content-Type: application/json" \\
  -d '{"url": "https://example.com/new-place"}'

curl -X DELETE ${base}/api/links/docs -H "X-Api-Key: $OVI_KEY"`}</Code>
      </Section>

      <Section title="Errors and limits">
        <ul className="grid list-disc gap-1.5 pl-5">
          <li>
            <code>400</code> means something in the request is wrong; the body says which field. <code>401</code> is a missing, wrong or revoked key, and <code>403</code> is a
            suspended account. <code>404</code> is a link that doesn&apos;t exist or isn&apos;t yours. <code>409</code> is a custom code that&apos;s taken.
          </li>
          <li>
            <code>429</code> means slow down. Making and changing links is limited per account, and listing and stats are limited too. A client that sends many wrong keys is blocked
            for a minute.
          </li>
          <li>Links to sites on Ovi&apos;s blocklist, or flagged by Google Safe Browsing where that is turned on, are refused.</li>
        </ul>
      </Section>

      <Section title="Running your own copy">
        <p>
          The same API is in the copy you <AppLink className={linkClass} href={PAGES.selfHost}>host yourself</AppLink>, and its address replaces the one above. A self-hosted
          server can also publish a live OpenAPI description of every endpoint: set <code>Swagger__Enabled=true</code> and open <code>/openapi/v1.json</code>.
        </p>
      </Section>
    </Guide>
  );
}
