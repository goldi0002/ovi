import { ArrowRight, ChevronDown, Link2, MousePointerClick, ShieldCheck, TimerOff } from "lucide-react";
import { useCallback, useEffect, useMemo, useState } from "react";
import { ApiError, isExpired, type Link, type OviApi } from "../api";
import { BulkResult } from "../components/BulkResult";
import { BULK_TEXTAREA_ID } from "../components/BulkShortenForm";
import { CopyButton } from "../components/CopyButton";
import { InstallBanner } from "../components/InstallBanner";
import { FAQ_ITEMS } from "../components/Faq";
import { LinkResult } from "../components/LinkResult";
import { SignInNote } from "../components/SignInNote";
import { ShortenCard } from "../components/ShortenCard";
import { UrlRunway } from "../components/UrlRunway";
import { EmptyState, Skeleton, StatTile } from "../components/ui/primitives";
import { displayUrl, formatDateTime, formatRelative } from "../format";
import { DEFAULT_STYLE, buildSvg, svgDataUrl } from "../qrStyle";
import { AppLink, PAGES } from "../router";
import { button, card, container, errorBox, focusRing, pageTitle, sectionTitle } from "../ui";
import { Brand } from "../components/Header";
import { MoreLinks } from "./GuidePages";
import { LegalLinks } from "./LegalPage";
import { usePageTitle } from "./common";

const numbers = new Intl.NumberFormat();

interface Props {
  api: OviApi;
  signedIn: boolean;
  /** First name or "Admin", for the greeting. */
  greetingName: string | null;
  anonymousLinkDays: number;
  onLogIn: () => void;
  onUnauthorized: () => void;
}

/**
 * The home page. Visitors get the shortener front and centre with a short explanation; signed-in users
 * get the dashboard, with the same shortener at the top. The shortener stays mounted when the session
 * changes, so a draft (or a bulk list after a sign-out) is never lost.
 */
export function HomePage({ api, signedIn, greetingName, anonymousLinkDays, onLogIn, onUnauthorized }: Props) {
  usePageTitle(signedIn ? "Dashboard" : null);
  // Bumped after every create, so the dashboard's numbers include the new links.
  const [version, setVersion] = useState(0);
  const changed = useCallback(() => setVersion((v) => v + 1), []);

  // What is in the URL box, for the hero.
  const [draft, setDraft] = useState("");

  return (
    <main className="flex-1">
      {signedIn ? <DashboardHeader name={greetingName} /> : <Hero url={draft} />}
      {/* The shortener floats half over the hero. */}
      <div className={`${container} relative z-10 ${signedIn ? "-mt-20" : "-mt-24 sm:-mt-28"}`}>
        <CreatePanel
          api={api}
          signedIn={signedIn}
          anonymousLinkDays={anonymousLinkDays}
          onLogIn={onLogIn}
          onUnauthorized={onUnauthorized}
          onChanged={changed}
          onUrlChange={setDraft}
        />
      </div>
      {signedIn ? <Dashboard api={api} version={version} onUnauthorized={onUnauthorized} /> : <LandingDetails />}
    </main>
  );
}

/** The shortener and, below it, the latest result: one link or a bulk batch. Showing one clears the other. */
export function CreatePanel({
  api,
  signedIn,
  anonymousLinkDays,
  onLogIn,
  onUnauthorized,
  onChanged,
  onUrlChange,
}: Omit<Props, "greetingName"> & { onChanged: () => void; onUrlChange?: (url: string) => void }) {
  const [created, setCreated] = useState<Link | null>(null);
  const [bulk, setBulk] = useState<Link[] | null>(null);
  const showCreated = useCallback(
    (link: Link) => {
      setBulk(null);
      setCreated(link);
      onChanged();
    },
    [onChanged],
  );
  const showBulk = useCallback(
    (links: Link[]) => {
      setCreated(null);
      setBulk(links);
      onChanged();
    },
    [onChanged],
  );
  const dismissBulk = useCallback(() => {
    setBulk(null);
    document.getElementById(BULK_TEXTAREA_ID)?.focus();
  }, []);

  // Signing out hides the dashboard; drop results that belonged to the account.
  useEffect(() => {
    if (!signedIn) {
      setCreated(null);
      setBulk(null);
    }
  }, [signedIn]);

  return (
    <div className="grid gap-4">
      <section className="rounded-2xl bg-surface p-4 shadow-lifted sm:p-6 lg:p-7" aria-label="Shorten a link" id="create">
        <ShortenCard
          api={api}
          signedIn={signedIn}
          ready
          anonymousLinkDays={anonymousLinkDays}
          onLogIn={onLogIn}
          onCreated={showCreated}
          onBulkCreated={showBulk}
          onUnauthorized={onUnauthorized}
          onUrlChange={onUrlChange}
        />
      </section>
      {created && <LinkResult link={created} signedIn={signedIn} onDismiss={() => setCreated(null)} />}
      {created && !signedIn && <SignInNote anonymousLinkDays={anonymousLinkDays} onLogIn={onLogIn} />}
      {bulk && <BulkResult links={bulk} onDismiss={dismissBulk} />}
    </div>
  );
}

/* ---------- Visitors ---------- */

function Hero({ url }: { url: string }) {
  return (
    <div className="on-hero -mt-px overflow-hidden">
      <div className={`${container} pt-8 pb-32 sm:pt-10 sm:pb-36 lg:pt-12`}>
        <h1 className="max-w-[19ch] text-[clamp(2.25rem,5.6vw,4.75rem)] leading-[1.02] font-bold tracking-[-0.04em] text-balance font-stretch-[116%]">
          Make any link short enough to share.
        </h1>
        <p className="mt-4 max-w-2xl text-base leading-relaxed text-pretty text-muted sm:mt-5 sm:text-xl">
          Get a short link and a QR code in a second. No account needed.
        </p>
        <div className="mt-7 sm:mt-8">
          <UrlRunway url={url} />
        </div>
      </div>
    </div>
  );
}

/** What comes with a link, each shown as the thing itself. The pictures are examples, hidden from screen readers. */
function LandingDetails() {
  return (
    <>
      <div className={`${container} pb-20 sm:pb-28`}>
        <ul className="mt-16 grid gap-4 sm:mt-24 lg:grid-cols-12 lg:gap-5">
          <li className={`${card} flex flex-col gap-8 p-6 sm:max-lg:flex-row sm:max-lg:items-center sm:p-8 lg:col-span-5 lg:row-span-2 lg:justify-between lg:p-10`}>
            <Benefit title="A QR code with every link" text="Download a sharp PNG for print, slides or packaging. It always points to your short link." />
            <SiteQrCode />
          </li>
          <li className={`${card} grid items-center gap-8 p-6 sm:grid-cols-2 sm:p-8 lg:col-span-7 lg:p-10`}>
            <Benefit title="Clicks, without tracking people" text="See clicks per day, where they came from, and which devices and browsers. Never IP addresses." />
            <SampleClicks />
          </li>
          <li className={`${card} grid items-center gap-8 p-6 sm:grid-cols-2 sm:p-8 lg:col-span-7 lg:p-10`}>
            <Benefit title="Your code, your expiry" text="Pick a code you can say out loud, like /launch, and set the day the link stops working." />
            <SampleCode />
          </li>
        </ul>
        <div className="mt-4 lg:mt-5">
          <InstallBanner />
        </div>
        <Faq />
      </div>
      <footer className="border-t border-line bg-surface">
        <div className={`${container} flex flex-wrap items-center justify-between gap-x-10 gap-y-5 py-10`}>
          <Brand />
          <div className="grid gap-3 lg:justify-items-end">
            <MoreLinks />
            <LegalLinks />
          </div>
        </div>
      </footer>
    </>
  );
}

function Benefit({ title, text }: { title: string; text: string }) {
  return (
    <div className="min-w-0 flex-1 lg:flex-none">
      <h2 className="text-xl leading-snug font-bold tracking-[-0.02em] text-balance font-stretch-[108%] sm:text-2xl">{title}</h2>
      <p className="mt-2 max-w-md text-[0.9375rem] leading-relaxed text-pretty text-muted sm:text-base">{text}</p>
    </div>
  );
}

/** A working QR code for this site. Always dark on white, in both themes, so it scans. */
function SiteQrCode() {
  const src = useMemo(() => svgDataUrl(buildSvg(window.location.origin, { ...DEFAULT_STYLE, foreground: "#0b1033" })), []);
  return (
    <div className="w-full max-w-72 self-center rounded-2xl bg-white p-3 shadow-control sm:max-lg:max-w-52 lg:max-w-80">
      <img src={src} alt="" width={320} height={320} className="aspect-square w-full" />
    </div>
  );
}

const SAMPLE_CLICKS = [18, 26, 22, 41, 37, 58, 49, 66, 61, 84, 72, 100];

function SampleClicks() {
  return (
    <div aria-hidden="true" className="flex h-32 items-end gap-1.5 border-b border-line-strong sm:h-36">
      {SAMPLE_CLICKS.map((height, i) => (
        <span key={i} className="flex-1 rounded-t-md bg-accent" style={{ height: `${height}%` }} />
      ))}
    </div>
  );
}

function SampleCode() {
  return (
    <div aria-hidden="true" className="grid min-w-0 gap-3">
      <p className="flex h-14 min-w-0 items-center rounded-full px-5 text-lg font-medium shadow-field">
        <span className="truncate text-muted">{window.location.host}/</span>
        <span className="font-bold text-accent-text">launch</span>
      </p>
      <p className="justify-self-start rounded-full bg-accent-soft px-4 py-2 text-sm font-medium text-accent-text">Expires 31 December</p>
    </div>
  );
}

// The answers here are repeated in the FAQPage structured data in index.html; see Faq.tsx.
function Faq() {
  return (
    <section aria-labelledby="faq-title" className="mt-20 grid gap-6 sm:mt-28 lg:grid-cols-12 lg:gap-5">
      <h2 id="faq-title" className={`${sectionTitle} lg:col-span-5`}>
        Good to know
      </h2>
      <div className="divide-y divide-line border-y border-line lg:col-span-7">
        {FAQ_ITEMS.map(({ q, a }) => (
          <details key={q} className="group">
            <summary
              className={`flex cursor-pointer list-none items-center justify-between gap-4 rounded-lg py-5 text-base font-semibold hover:text-accent-text ${focusRing}`}
            >
              {q}
              <ChevronDown className="chevron size-5 shrink-0 text-muted transition-[rotate] duration-200" aria-hidden="true" />
            </summary>
            <p className="-mt-1 max-w-[68ch] pr-9 pb-6 text-[0.9375rem] leading-relaxed text-muted">{a}</p>
          </details>
        ))}
      </div>
    </section>
  );
}

/* ---------- Signed in ---------- */

function greeting(now = new Date()): string {
  const hour = now.getHours();
  return hour < 5 ? "Good evening" : hour < 12 ? "Good morning" : hour < 18 ? "Good afternoon" : "Good evening";
}

function DashboardHeader({ name }: { name: string | null }) {
  return (
    <div className="on-hero">
      <div className={`${container} pt-8 pb-28 sm:pt-12`}>
        <h1 className={pageTitle}>
          {greeting()}
          {name ? `, ${name}` : ""}
        </h1>
        <p className="mt-2 text-[0.9375rem] text-muted sm:text-base">Make a new link, or check how your links are doing.</p>
      </div>
    </div>
  );
}

/** The most links the dashboard reads to add up clicks (10 requests of 100). */
export const DASHBOARD_MAX_LINKS = 1000;
const BATCH = 100;

interface Summary {
  total: number;
  active: number;
  expired: number;
  clicks: number;
  /** How many links the click total covers; less than total for very large accounts. */
  counted: number;
  madeThisWeek: number;
  expiringSoon: number;
  lastClick: string | null;
  recent: Link[];
  top: Link[];
}

function summarise(links: Link[], total: number, active: number, expired: number, now = new Date()): Summary {
  const week = 7 * 86_400_000;
  const lastClick = links.reduce<string | null>((latest, l) => (l.lastClickedAt && (!latest || l.lastClickedAt > latest) ? l.lastClickedAt : latest), null);
  return {
    total,
    active,
    expired,
    clicks: links.reduce((sum, l) => sum + l.clicks, 0),
    counted: links.length,
    madeThisWeek: links.filter((l) => now.getTime() - new Date(l.createdAt).getTime() < week).length,
    expiringSoon: links.filter((l) => l.expiresAt && !isExpired(l, now) && new Date(l.expiresAt).getTime() - now.getTime() < week).length,
    lastClick,
    recent: links.slice(0, 5),
    top: [...links].filter((l) => l.clicks > 0).sort((a, b) => b.clicks - a.clicks).slice(0, 5),
  };
}

/** Reads the account's links (newest first, up to DASHBOARD_MAX_LINKS) and the active and expired counts. */
function useSummary(api: OviApi, version: number, onUnauthorized: () => void) {
  const [summary, setSummary] = useState<Summary | null>(null);
  const [error, setError] = useState<string | null>(null);

  useEffect(() => {
    let live = true;
    (async () => {
      try {
        const [firstPage, active, expired] = await Promise.all([
          api.list(1, BATCH),
          api.list(1, 1, { status: "active" }),
          api.list(1, 1, { status: "expired" }),
        ]);
        const links = [...firstPage.items];
        const pages = Math.min(Math.ceil(firstPage.total / BATCH), DASHBOARD_MAX_LINKS / BATCH);
        for (let page = 2; page <= pages && live; page++) links.push(...(await api.list(page, BATCH)).items);
        if (live) {
          setSummary(summarise(links, firstPage.total, active.total, expired.total));
          setError(null);
        }
      } catch (err) {
        if (!live) return;
        if (err instanceof ApiError && err.status === 401) return onUnauthorized();
        setError(err instanceof ApiError ? err.message : "Couldn't load your dashboard.");
      }
    })();
    return () => {
      live = false;
    };
  }, [api, version, onUnauthorized]);

  return { summary, error };
}

function Dashboard({ api, version, onUnauthorized }: { api: OviApi; version: number; onUnauthorized: () => void }) {
  const { summary, error } = useSummary(api, version, onUnauthorized);
  const loading = summary === null && error === null;

  return (
    <div className={`${container} mt-6 grid grid-cols-[minmax(0,1fr)] gap-6 pb-10 sm:mt-8`}>
      {error && (
        <p className={errorBox} role="alert">
          {error}
        </p>
      )}

      <section aria-label="Overview">
        <dl className="grid grid-cols-4 gap-px overflow-hidden rounded-2xl bg-line shadow-card max-xl:grid-cols-2">
          <StatTile
            plain
            icon={<Link2 />}
            label="Total links"
            loading={loading}
            value={summary && numbers.format(summary.total)}
            note={summary && (summary.madeThisWeek > 0 ? `${numbers.format(summary.madeThisWeek)} made this week` : "None made this week")}
          />
          <StatTile
            plain
            icon={<MousePointerClick />}
            label="Total clicks"
            loading={loading}
            value={summary && numbers.format(summary.clicks)}
            note={
              summary &&
              (summary.counted < summary.total
                ? `Across your newest ${numbers.format(summary.counted)} links`
                : summary.lastClick
                  ? `Last click ${formatRelative(summary.lastClick)}`
                  : "No clicks yet")
            }
          />
          <StatTile
            plain
            icon={<ShieldCheck />}
            label="Active links"
            loading={loading}
            value={summary && numbers.format(summary.active)}
            note={
              summary &&
              (summary.expiringSoon > 0 ? (
                <NoteLink href={`${PAGES.links}?status=active&sort=expiring`}>
                  {numbers.format(summary.expiringSoon)} {summary.expiringSoon === 1 ? "expires" : "expire"} within a week
                </NoteLink>
              ) : (
                "Working right now"
              ))
            }
          />
          <StatTile
            plain
            icon={<TimerOff />}
            label="Expired links"
            loading={loading}
            value={summary && numbers.format(summary.expired)}
            note={summary && (summary.expired > 0 ? <NoteLink href={`${PAGES.links}?status=expired`}>See expired links</NoteLink> : "None so far")}
          />
        </dl>
      </section>

      {summary && summary.total === 0 ? (
        <EmptyState
          icon={<Link2 />}
          title="Your links will appear here"
          description="Your newest links and their clicks will be listed here. Paste a URL above to create your first."
        />
      ) : (
        <div className="grid gap-6 lg:grid-cols-[minmax(0,3fr)_minmax(0,2fr)]">
          <Panel title="Recent links" action={{ href: PAGES.links, label: "View all" }}>
            {loading ? (
              <ListSkeleton />
            ) : (
              <ul className="divide-y divide-line">
                {summary?.recent.map((link) => (
                  <li key={link.code} className="flex items-center gap-3 px-5 py-3.5 sm:px-6">
                    <div className="min-w-0 flex-1">
                      <a
                        href={link.shortUrl}
                        target="_blank"
                        rel="noreferrer"
                        className={`block truncate text-[0.9375rem] font-semibold underline-offset-4 hover:underline ${
                          isExpired(link) ? "text-muted" : "text-accent-text"
                        }`}
                        title={link.shortUrl}
                      >
                        {displayUrl(link.shortUrl)}
                      </a>
                      <p className="truncate text-xs text-muted" title={link.url}>
                        {link.url}
                      </p>
                    </div>
                    <div className="shrink-0 text-right text-xs text-muted max-sm:hidden">
                      <p className="font-medium text-ink">
                        {numbers.format(link.clicks)} {link.clicks === 1 ? "click" : "clicks"}
                      </p>
                      <p title={formatDateTime(link.createdAt)}>{formatRelative(link.createdAt)}</p>
                    </div>
                    <CopyButton text={link.shortUrl} iconOnly label="Copy link" ariaLabel={`Copy ${displayUrl(link.shortUrl)}`} />
                  </li>
                ))}
              </ul>
            )}
          </Panel>

          <Panel title="Top links" action={{ href: PAGES.analytics, label: "Analytics" }}>
            {loading ? (
              <ListSkeleton />
            ) : summary && summary.top.length > 0 ? (
              <ol className="grid gap-1 px-2 py-2">
                {summary.top.map((link) => (
                  <li key={link.code}>
                    <AppLink
                      href={`${PAGES.analytics}?code=${encodeURIComponent(link.code)}`}
                      className={`grid gap-2 rounded-xl px-3 py-2.5 sm:px-4 hover:bg-hover ${focusRing}`}
                      aria-label={`Analytics for /${link.code}, ${numbers.format(link.clicks)} clicks`}
                    >
                      <span className="flex items-baseline justify-between gap-3 text-sm">
                        <span className="truncate font-semibold">/{link.code}</span>
                        <span className="shrink-0 font-medium">{numbers.format(link.clicks)}</span>
                      </span>
                      <span className="block h-1.5 overflow-hidden rounded-full bg-segment" aria-hidden="true">
                        <span
                          className="block h-full rounded-full bg-accent"
                          style={{ width: `${Math.max(4, (link.clicks / summary.top[0].clicks) * 100)}%` }}
                        />
                      </span>
                    </AppLink>
                  </li>
                ))}
              </ol>
            ) : (
              <EmptyState plain icon={<MousePointerClick />} title="No clicks yet" description="Share a link and its clicks will show up here." />
            )}
          </Panel>
        </div>
      )}

      <InstallBanner />
    </div>
  );
}

/** A tile's note that opens the links it counts. */
function NoteLink({ href, children }: { href: string; children: React.ReactNode }) {
  return (
    <AppLink href={href} className={`rounded font-medium text-accent-text underline-offset-2 hover:underline ${focusRing}`}>
      {children}
    </AppLink>
  );
}

function Panel({ title, action, children }: { title: string; action: { href: string; label: string }; children: React.ReactNode }) {
  return (
    <section className={`${card} overflow-hidden`} aria-label={title}>
      <div className="flex items-center justify-between gap-3 border-b border-line py-3 pr-4 pl-5 sm:pl-6">
        <h2 className="text-base font-bold tracking-[-0.01em]">{title}</h2>
        <AppLink href={action.href} className={button("ghost", "sm", "-mr-2 text-accent-text")}>
          {action.label}
          <ArrowRight />
        </AppLink>
      </div>
      {children}
    </section>
  );
}

function ListSkeleton() {
  return (
    <div className="grid gap-4 px-5 py-4" role="status" aria-label="Loading">
      {[0, 1, 2, 3].map((i) => (
        <div key={i} className="grid gap-2">
          <Skeleton className="h-3.5 w-1/3" />
          <Skeleton className="h-3 w-2/3" />
        </div>
      ))}
    </div>
  );
}
