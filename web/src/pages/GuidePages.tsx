import { type ReactNode, useState } from "react";
import type { Link, OviApi } from "../api";
import { LinkResult } from "../components/LinkResult";
import { SignInNote } from "../components/SignInNote";
import { ShortenCard } from "../components/ShortenCard";
import { AppLink, PAGES } from "../router";
import { button, card, container, focusRing } from "../ui";
import { LegalLinks } from "./LegalPage";
import { usePageTitle } from "./common";

/** The project's home, for people who want the source code or to run their own copy. */
export const SOURCE_URL = "https://github.com/goldi0002/ovi";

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
      <AppLink className={cls} href={PAGES.selfHost}>
        Self-host Ovi
      </AppLink>
      <AppLink className={cls} href={PAGES.bitlyAlternative}>
        Bitly alternative
      </AppLink>
      <a className={cls} href={SOURCE_URL} target="_blank" rel="noopener noreferrer">
        Source code
      </a>
    </nav>
  );
}

function Guide({ title, intro, children }: { title: string; intro: string; children: ReactNode }) {
  return (
    <main className={`${container} flex-1 py-8 sm:py-12`}>
      <article className="mx-auto max-w-2xl">
        <h1 className="text-[1.75rem] leading-tight font-semibold tracking-[-0.02em] text-balance sm:text-[2.25rem]">{title}</h1>
        <p className="mt-3 text-base leading-relaxed text-muted sm:text-[1.0625rem]">{intro}</p>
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
      <h2 className="text-lg font-semibold tracking-[-0.01em]">{title}</h2>
      <div className="mt-2 grid gap-3 text-[0.9375rem] leading-relaxed text-muted [&_strong]:font-semibold [&_strong]:text-ink">{children}</div>
    </section>
  );
}

function Code({ children }: { children: string }) {
  return (
    <pre className="overflow-x-auto rounded-lg bg-subtle p-4 text-[0.8125rem] leading-relaxed text-ink">
      <code>{children}</code>
    </pre>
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
        <section className={`${card} p-4 sm:p-5`} aria-label="Make a QR code">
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

/* ---------- Self-hosting ---------- */

const COMPOSE = `curl -O https://raw.githubusercontent.com/goldi0002/ovi/main/docker-compose.yml
curl -o .env https://raw.githubusercontent.com/goldi0002/ovi/main/.env.example
# Edit .env: set OVI_PUBLIC_URL, OVI_API_KEY and POSTGRES_PASSWORD
docker compose up -d`;

const CADDY = `links.example.com {
    reverse_proxy localhost:8080
}`;

/** A page for people looking for a self-hosted URL shortener. */
export function SelfHostPage() {
  usePageTitle("Self-host a URL shortener");
  return (
    <Guide
      title="Self-host a URL shortener"
      intro="Ovi is free, open-source software. Run it on your own server with Docker Compose: the app and a Postgres database, with short links, QR codes and click stats that don't track people."
    >
      <div className="mt-8 flex flex-wrap gap-2">
        <a className={button("primary", "md")} href={`${SOURCE_URL}#self-host-with-docker-compose`} target="_blank" rel="noopener noreferrer">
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
        <p>
          Ovi is then on <strong>http://localhost:8080</strong>. Upgrading is <code>docker compose pull &amp;&amp; docker compose up -d</code>.
        </p>
      </Section>

      <Section title="Put it on your own domain">
        <p>
          For a public site, put a reverse proxy with TLS in front. With Caddy, which fetches the certificate for you, this is the whole config. Then set{" "}
          <code>OVI_PUBLIC_URL</code> to that address.
        </p>
        <Code>{CADDY}</Code>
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
          <li>Press <strong>Campaign tags</strong>, and fill in the source (where the link is posted) and, if you like, the medium, campaign, term and content.</li>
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

/** An honest comparison page for people looking for an alternative to a hosted shortener. */
export function BitlyAlternativePage() {
  usePageTitle("A Bitly alternative");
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
