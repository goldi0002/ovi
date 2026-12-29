import { Download, ExternalLink, Palette, Plus, Printer, QrCode, SearchX, X } from "lucide-react";
import { useCallback, useEffect, useRef, useState } from "react";
import { ApiError, isExpired, type Link, type OviApi, type Page } from "../api";
import { CopyButton } from "../components/CopyButton";
import { MAX_SHEET_CODES, QrSheet } from "../components/QrSheet";
import { QrStyleDialog } from "../components/QrStyleDialog";
import { Pager, SEARCH_DELAY_MS } from "../components/LinksTable";
import { Badge, EmptyState, PageHeader, SearchField, Skeleton } from "../components/ui/primitives";
import { displayUrl } from "../format";
import { AppLink, PAGES } from "../router";
import { button, card, container, errorBox, iconButton } from "../ui";
import { SignedOutPanel, usePageTitle } from "./common";

const PAGE_SIZE = 24;

interface Props {
  api: OviApi;
  state: "loading" | "signedIn" | "signedOut";
  onLogIn: () => void;
  onUnauthorized: () => void;
}

/** Every link's QR code, ready to download. */
export function QrCodesPage({ api, state, onLogIn, onUnauthorized }: Props) {
  usePageTitle("QR Codes");
  return (
    <main className={`${container} flex-1 py-8 sm:py-10`}>
      <PageHeader title="QR Codes" description="Download a code for print or slides, or style it with your colours and logo. Tick several to print them on one sheet." />
      {state === "loading" ? null : state === "signedIn" ? (
        <QrGrid api={api} onUnauthorized={onUnauthorized} />
      ) : (
        <SignedOutPanel title="Sign in to see your QR codes" onLogIn={onLogIn} />
      )}
    </main>
  );
}

function QrGrid({ api, onUnauthorized }: { api: OviApi; onUnauthorized: () => void }) {
  const [typed, setTyped] = useState("");
  const [q, setQ] = useState("");
  const [page, setPage] = useState(1);
  const [data, setData] = useState<Page<Link> | null>(null);
  const [error, setError] = useState<string | null>(null);
  const [styling, setStyling] = useState<Link | null>(null);
  /** The links ticked for the print sheet, kept across pages and searches. */
  const [selected, setSelected] = useState<Map<string, Link>>(new Map());
  const [sheetOpen, setSheetOpen] = useState(false);
  const closeSheet = useCallback(() => setSheetOpen(false), []);
  const latest = useRef(0);

  useEffect(() => {
    const term = typed.trim();
    if (term === q) return;
    const timer = setTimeout(() => {
      setQ(term);
      setPage(1);
    }, SEARCH_DELAY_MS);
    return () => clearTimeout(timer);
  }, [typed, q]);

  useEffect(() => {
    const id = ++latest.current;
    api
      .list(page, PAGE_SIZE, { q })
      .then((result) => {
        if (id !== latest.current) return;
        setData(result);
        setError(null);
      })
      .catch((err) => {
        if (id !== latest.current) return;
        if (err instanceof ApiError && err.status === 401) return onUnauthorized();
        setError(err instanceof ApiError ? err.message : "Couldn't load your links.");
      });
  }, [api, page, q, onUnauthorized]);

  function toggle(link: Link) {
    setSelected((prev) => {
      const next = new Map(prev);
      if (!next.delete(link.code)) next.set(link.code, link);
      return next;
    });
  }

  const printable = [...selected.values()];
  const tooMany = printable.length > MAX_SHEET_CODES;
  const totalPages = data ? Math.max(1, Math.ceil(data.total / PAGE_SIZE)) : 1;

  if (data && data.total === 0 && !q) {
    return (
      <EmptyState
        icon={<QrCode />}
        title="No QR codes yet"
        description="Every link you create gets a QR code you can preview and download here. Create a link to get your first one."
        action={
          <AppLink href={`${PAGES.home}#shorten`} className={button("primary", "md")}>
            <Plus />
            Create a link
          </AppLink>
        }
      />
    );
  }

  return (
    <div className="grid gap-5">
      <SearchField value={typed} onChange={setTyped} label="Search QR codes" placeholder="Search by code or destination" className="sm:max-w-sm" />

      {selected.size > 0 && (
        <div className="flex flex-wrap items-center gap-2 rounded-xl bg-subtle px-4 py-2 text-[0.8125rem]" role="region" aria-label="Selected QR codes">
          <span className="mr-auto font-medium" aria-live="polite">
            {selected.size} selected
            {tooMany && <span className="ml-2 font-normal text-muted">A sheet holds {MAX_SHEET_CODES}, so the first {MAX_SHEET_CODES} will print.</span>}
          </span>
          <button type="button" className={button("default", "sm")} onClick={() => setSheetOpen(true)} disabled={printable.length === 0}>
            <Printer />
            Print sheet
          </button>
          <button type="button" className={iconButton} onClick={() => setSelected(new Map())} aria-label="Clear selection" data-tip="Clear selection">
            <X />
          </button>
        </div>
      )}

      {error && (
        <p className={errorBox} role="alert">
          {error}
        </p>
      )}

      {data && data.items.length === 0 && (
        <EmptyState
          icon={<SearchX />}
          title={`No links match “${q}”.`}
          action={
            <button type="button" className={button("default", "md")} onClick={() => setTyped("")}>
              Show all QR codes
            </button>
          }
        />
      )}

      <ul className="grid grid-cols-[repeat(auto-fill,minmax(min(15.5rem,100%),1fr))] gap-4 max-sm:gap-3" aria-label="QR codes">
        {!data &&
          Array.from({ length: 8 }, (_, i) => (
            <li key={i} className={`${card} grid gap-3 p-4`}>
              <Skeleton className="aspect-square w-full rounded-xl" />
              <Skeleton className="h-4 w-24" />
              <Skeleton className="h-3 w-full" />
            </li>
          ))}
        {data?.items.map((link) => (
          <li key={link.code} className={`${card} group grid content-start gap-3 p-4 transition-shadow hover:shadow-card-hover max-sm:grid-cols-[7rem_minmax(0,1fr)] max-sm:grid-rows-[1fr_auto] max-sm:gap-x-4 max-sm:gap-y-2`}>
            {isExpired(link) ? (
              // The server stops serving a link's QR code once the link expires.
              <div className="relative grid aspect-square place-items-center rounded-xl bg-subtle text-center max-sm:row-span-2">
                <span className="grid justify-items-center gap-2 px-4 text-xs text-muted">
                  <QrCode className="size-8 opacity-40" aria-hidden="true" />
                  <span className="max-sm:hidden">The link has expired, so its QR code no longer works.</span>
                </span>
                <span className="absolute top-2 right-2 max-sm:top-1.5 max-sm:right-1.5">
                  <Badge dot>Expired</Badge>
                </span>
              </div>
            ) : (
              // Always on white, in both themes: scanners need dark modules on a light ground.
              <a
                href={link.qrCodeUrl}
                target="_blank"
                rel="noreferrer"
                className="block rounded-xl bg-white p-3 shadow-control max-sm:row-span-2 max-sm:p-2"
                aria-label={`Open the QR code for /${link.code}`}
              >
                <img src={link.qrCodeUrl} alt="" loading="lazy" width={200} height={200} className="aspect-square w-full" />
              </a>
            )}
            <div className="flex min-w-0 items-start gap-2">
              <div className="min-w-0 flex-1">
              <p className="truncate text-[0.9375rem] font-semibold" title={link.shortUrl}>
                {/* A phone's card has room for the code, which is the part that tells links apart. */}
                <span className="max-sm:hidden">{displayUrl(link.shortUrl).slice(0, -link.code.length - 1)}</span>/{link.code}
              </p>
              <p className="truncate text-xs text-muted" title={link.url}>
                {link.url}
              </p>
            </div>
              <label className="-m-2.5 flex p-2.5">
                <input
                  type="checkbox"
                  className="size-4.5 cursor-pointer accent-accent disabled:cursor-not-allowed disabled:opacity-40"
                  aria-label={`Select /${link.code} for printing`}
                  disabled={isExpired(link)}
                  checked={selected.has(link.code)}
                  onChange={() => toggle(link)}
                />
              </label>
            </div>
            <div className="-mr-1.5 flex items-center gap-0.5">
              {isExpired(link) ? (
                <button type="button" className={button("default", "sm", "flex-1")} disabled>
                  <Download />
                  PNG
                </button>
              ) : (
                <a className={button("default", "sm", "flex-1")} href={link.qrCodeUrl} download={`${link.code}-qr.png`} aria-label={`Download the QR code for /${link.code}`}>
                  <Download />
                  PNG
                </a>
              )}
              <button
                type="button"
                className={iconButton}
                disabled={isExpired(link)}
                onClick={() => setStyling(link)}
                aria-label={`Style the QR code for /${link.code}`}
                data-tip="Style QR"
              >
                <Palette />
              </button>
              <CopyButton text={link.shortUrl} iconOnly label="Copy link" ariaLabel={`Copy ${displayUrl(link.shortUrl)}`} />
              <a className={iconButton} href={link.shortUrl} target="_blank" rel="noreferrer" aria-label={`Open /${link.code}`} data-tip="Open link">
                <ExternalLink />
              </a>
            </div>
          </li>
        ))}
      </ul>

      {sheetOpen && <QrSheet links={printable} onClose={closeSheet} />}
      {styling && <QrStyleDialog link={styling} onClose={() => setStyling(null)} />}

      {data && totalPages > 1 && (
        <Pager
          page={page}
          totalPages={totalPages}
          onPage={(p) => {
            setPage(p);
            window.scrollTo(0, 0);
          }}
        />
      )}
    </div>
  );
}
