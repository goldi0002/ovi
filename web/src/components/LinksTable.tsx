import { ChartColumn, ChevronDown, ChevronLeft, ChevronRight, Copy, Download, Link2, Lock, Pencil, Plus, QrCode, RefreshCw, SearchX, Trash2, X } from "lucide-react";
import { useCallback, useEffect, useRef, useState } from "react";
import { ApiError, isExpired, isUsedUp, type Link, type LinkSort, type LinkStatus, type OviApi, type Page, type TagCount } from "../api";
import { displayUrl, formatDateTime, formatRelative, usesLeftText } from "../format";
import { downloadLinksCsv, shortLinksText } from "../linksExport";
import { AppLink, navigate, PAGES, useSearch } from "../router";
import { normalizeTag } from "../tags";
import { button, card, errorBox, focusRing, iconButton, input } from "../ui";
import { CopyButton } from "./CopyButton";
import { EditLinkDialog } from "./EditLinkDialog";
import { StatsDialog } from "./StatsDialog";
import { useConfirm } from "./ui/Confirm";
import { Badge, EmptyState, SearchField, SegmentedControl, Skeleton } from "./ui/primitives";
import { useToast } from "./ui/Toast";

const PAGE_SIZE = 20;

/** How long typing pauses before the search runs, so each key doesn't fire a request. */
export const SEARCH_DELAY_MS = 300;

const STATUSES: { value: LinkStatus; label: string; heading: string }[] = [
  { value: "all", label: "All", heading: "All links" },
  { value: "active", label: "Active", heading: "Active links" },
  { value: "expired", label: "Expired", heading: "Expired links" },
];

const SORTS: { value: LinkSort; label: string }[] = [
  { value: "newest", label: "Newest" },
  { value: "clicks", label: "Most clicked" },
  { value: "expiring", label: "Expiring soon" },
];

/**
 * The search, status, sort and tag the address holds (?q=docs&status=active&sort=clicks&tag=work); anything unknown
 * means the default.
 */
function readUrlState(search: string): { q: string; status: LinkStatus; sort: LinkSort; tag: string } {
  const params = new URLSearchParams(search);
  const status = params.get("status");
  const sort = params.get("sort");
  return {
    q: (params.get("q") ?? "").trim().slice(0, 100),
    status: STATUSES.find((s) => s.value === status)?.value ?? "all",
    sort: SORTS.find((s) => s.value === sort)?.value ?? "newest",
    tag: normalizeTag(params.get("tag") ?? "") ?? "",
  };
}

/** A tag as a toggle: pressed when the list is filtered by it. */
function TagFilterChip({ tag, count, pressed, onToggle }: { tag: string; count?: number; pressed: boolean; onToggle: () => void }) {
  return (
    <button
      type="button"
      aria-pressed={pressed}
      onClick={onToggle}
      className={`inline-flex h-7 cursor-pointer items-center gap-1.5 rounded-full px-2.5 text-xs font-medium transition-colors ${focusRing} ${
        pressed ? "bg-accent text-on-accent hover:bg-accent-hover" : "bg-subtle text-muted hover:bg-hover hover:text-ink"
      }`}
    >
      {tag}
      {count !== undefined && <span className={pressed ? "" : "text-placeholder"}>{count}</span>}
      {pressed && <X className="size-3" aria-hidden="true" />}
    </button>
  );
}

interface Props {
  api: OviApi;
  onUnauthorized: () => void;
}

// A fixed-layout table from md up, so long URLs are cut off instead of widening the page.
// Below md each row becomes a small card: code and clicks, then the destination, then status and actions.
const th = "border-b border-line px-4 py-3 text-left text-[0.8125rem] font-medium text-muted first:pl-6 last:pr-5";
const td = "px-4 py-3.5 align-middle first:pl-6 last:pr-5 max-xl:p-0 max-xl:first:pl-0 max-xl:last:pr-0";

/** Whether a link works, until when, and how many uses it has left. */
export function Status({ link }: { link: Link }) {
  if (isUsedUp(link)) return <Badge dot>Used up</Badge>;
  if (isExpired(link)) return <Badge dot>Expired</Badge>;
  const uses = usesLeftText(link);
  const state = link.expiresAt ? (
    <Badge dot tone="warning" title={formatDateTime(link.expiresAt)}>
      Expires {formatRelative(link.expiresAt)}
    </Badge>
  ) : (
    <Badge dot tone="success">
      Active
    </Badge>
  );
  if (!uses) return state;
  return (
    <span className="flex flex-col items-start gap-1">
      {state}
      <span className="text-xs text-muted">{uses}</span>
    </span>
  );
}

export function LinksTable({ api, onUnauthorized }: Props) {
  const [page, setPage] = useState(1);
  const [data, setData] = useState<Page<Link> | null>(null);
  const [error, setError] = useState<string | null>(null);
  const [loading, setLoading] = useState(true);
  const [deleting, setDeleting] = useState<string | null>(null);
  const [statsFor, setStatsFor] = useState<Link | null>(null);
  const closeStats = useCallback(() => setStatsFor(null), []);
  const [editing, setEditing] = useState<Link | null>(null);
  const closeEdit = useCallback(() => setEditing(null), []);
  /** What's typed in the search box; `q` follows it after a pause. */
  const [initial] = useState(() => readUrlState(window.location.search));
  const [search, setSearch] = useState(initial.q);
  const [q, setQ] = useState(initial.q);
  const [status, setStatus] = useState<LinkStatus>(initial.status);
  const [sort, setSort] = useState<LinkSort>(initial.sort);
  const [tag, setTag] = useState(initial.tag);
  /** The caller's tags, for the filter chips. */
  const [tags, setTags] = useState<TagCount[]>([]);
  // Only the latest request may update the table, so a slow earlier search can't overwrite a newer one.
  const latest = useRef(0);
  const confirm = useConfirm();
  const notify = useToast();
  /** The links ticked for bulk actions, kept across pages and searches. */
  const [selected, setSelected] = useState<Map<string, Link>>(new Map());
  const [bulkBusy, setBulkBusy] = useState(false);

  const load = useCallback(async () => {
    const id = ++latest.current;
    setLoading(true);
    setError(null);
    try {
      const result = await api.list(page, PAGE_SIZE, { q, status, sort, tag });
      if (id === latest.current) setData(result);
    } catch (err) {
      if (id !== latest.current) return;
      if (err instanceof ApiError && err.status === 401) return onUnauthorized();
      setError(err instanceof ApiError ? err.message : "Couldn't load links.");
    } finally {
      if (id === latest.current) setLoading(false);
    }
  }, [api, page, q, status, sort, tag, onUnauthorized]);

  useEffect(() => {
    void load();
  }, [load]);

  // The chips are a convenience: if they can't load, the list still works, so stay quiet.
  const loadTags = useCallback(async () => {
    try {
      setTags(await api.tags());
    } catch {
      // Keep the chips there were.
    }
  }, [api]);

  useEffect(() => {
    void loadTags();
  }, [loadTags]);

  useEffect(() => {
    const term = search.trim();
    if (term === q) return;
    const timer = setTimeout(() => {
      setQ(term);
      setPage(1);
    }, SEARCH_DELAY_MS);
    return () => clearTimeout(timer);
  }, [search, q]);

  // Keep the address in step with the search, status, sort and tag (defaults leave no trace), so a reload or a shared
  // link shows the same list. Replacing, not pushing, so Back doesn't step through every keystroke.
  useEffect(() => {
    const params = new URLSearchParams(window.location.search);
    const state = [["q", q], ["status", status === "all" ? "" : status], ["sort", sort === "newest" ? "" : sort], ["tag", tag]];
    for (const [key] of state) params.delete(key);
    for (const [key, value] of state) if (value) params.set(key, value); // a fixed order, so the address is stable
    const query = params.toString();
    if (query !== window.location.search.slice(1)) navigate(`?${query}${window.location.hash}`, { replace: true });
  }, [q, status, sort, tag]);

  // Back and forward change the address without touching our state, so follow it.
  const urlSearch = useSearch();
  useEffect(() => {
    const fromUrl = readUrlState(urlSearch);
    if (fromUrl.q === q && fromUrl.status === status && fromUrl.sort === sort && fromUrl.tag === tag) return;
    setSearch(fromUrl.q);
    setQ(fromUrl.q);
    setStatus(fromUrl.status);
    setSort(fromUrl.sort);
    setTag(fromUrl.tag);
    setPage(1);
    // Only an address change should pull state in; our own writes keep them equal.
  }, [urlSearch]);

  function changeSort(next: LinkSort) {
    setSort(next);
    setPage(1);
  }

  function changeStatus(next: LinkStatus) {
    setStatus(next);
    setPage(1);
  }

  /** Filters by the tag, or stops filtering when it is the current one. */
  function toggleTag(next: string) {
    setTag((current) => (current === next ? "" : next));
    setPage(1);
  }

  function clearFilters() {
    setSearch("");
    setQ("");
    setStatus("all");
    setTag("");
    setPage(1);
  }

  const saved = useCallback(
    (updated: Link) => {
      setData((d) => d && { ...d, items: d.items.map((l) => (l.code === updated.code ? updated : l)) });
      setEditing(null);
      void loadTags();
    },
    [loadTags],
  );

  const filtered = q !== "" || status !== "all" || tag !== "";
  // The current tag stays visible as a chip even when no link carries it any more (or it came from a shared address).
  const tagChips: { name: string; links?: number }[] = tag && !tags.some((t) => t.name === tag) ? [...tags, { name: tag }] : tags;

  async function remove(code: string) {
    const ok = await confirm({
      title: `Delete /${code}?`,
      message: "Anyone using it will get “not found”, and the code can't be used again.",
      confirmLabel: "Delete link",
      destructive: true,
    });
    if (!ok) return;
    setDeleting(code);
    try {
      await api.remove(code);
      notify(`Deleted /${code}`);
      void loadTags();
      // Step back a page if this removed the last item on it.
      if (data && data.items.length === 1 && page > 1) setPage(page - 1);
      else await load();
    } catch (err) {
      if (err instanceof ApiError && err.status === 401) return onUnauthorized();
      setError(err instanceof ApiError ? err.message : "Couldn't delete the link.");
    } finally {
      setDeleting(null);
    }
  }

  function toggle(link: Link) {
    setSelected((prev) => {
      const next = new Map(prev);
      if (!next.delete(link.code)) next.set(link.code, link);
      return next;
    });
  }

  function togglePage(on: boolean) {
    if (!data) return;
    setSelected((prev) => {
      const next = new Map(prev);
      for (const l of data.items) {
        if (on) next.set(l.code, l);
        else next.delete(l.code);
      }
      return next;
    });
  }

  async function copySelected() {
    try {
      await navigator.clipboard.writeText(shortLinksText([...selected.values()]));
      notify(selected.size === 1 ? "Copied 1 link" : `Copied ${selected.size} links`);
    } catch {
      notify("Couldn't copy. Export a CSV instead.", "error");
    }
  }

  async function removeSelected() {
    const codes = [...selected.keys()];
    const ok = await confirm({
      title: codes.length === 1 ? `Delete /${codes[0]}?` : `Delete ${codes.length} links?`,
      message: "Anyone using them will get “not found”, and the codes can't be used again.",
      confirmLabel: codes.length === 1 ? "Delete link" : `Delete ${codes.length} links`,
      destructive: true,
    });
    if (!ok) return;
    setBulkBusy(true);
    const failed: string[] = [];
    let unauthorized = false;
    for (const code of codes) {
      try {
        await api.remove(code);
      } catch (err) {
        if (err instanceof ApiError && err.status === 401) unauthorized = true;
        failed.push(code);
        if (unauthorized) break;
      }
    }
    setBulkBusy(false);
    if (unauthorized) return onUnauthorized();
    void loadTags();
    // Only the links that couldn't be deleted stay selected.
    setSelected(new Map([...selected].filter(([code]) => failed.includes(code))));
    const deleted = codes.length - failed.length;
    if (failed.length === 0) notify(deleted === 1 ? "Deleted 1 link" : `Deleted ${deleted} links`);
    // The page may now be past the end; step back if everything on it went (the reload then follows from the page change).
    if (failed.length === 0 && data && deleted >= data.items.length && page > 1) return setPage(page - 1);
    await load();
    // Set after the reload, which clears the error.
    if (failed.length > 0)
      setError(`Deleted ${deleted} of ${codes.length} links. Couldn't delete ${failed.map((c) => `/${c}`).join(", ")}.`);
  }

  const pageAll = !!data && data.items.length > 0 && data.items.every((l) => selected.has(l.code));
  const pageSome = !!data && data.items.some((l) => selected.has(l.code));

  const totalPages = data ? Math.max(1, Math.ceil(data.total / PAGE_SIZE)) : 1;
  const first = data ? (page - 1) * PAGE_SIZE + 1 : 0;
  const lastShown = data ? Math.min(data.total, (page - 1) * PAGE_SIZE + data.items.length) : 0;

  return (
    <section aria-label="Your links" className="grid gap-4">
      <div className="flex flex-wrap items-center gap-2">
        <SearchField
          value={search}
          onChange={setSearch}
          label="Search links"
          placeholder="Search by code or destination"
          className="min-w-48 flex-1 sm:max-w-sm"
        />
        <SegmentedControl
          label="Status"
          options={STATUSES}
          value={status}
          onChange={changeStatus}
          className="max-sm:flex max-sm:w-full max-sm:[&>button]:flex-1"
        />
        <label className="flex items-center gap-2 whitespace-nowrap text-[0.8125rem] font-medium text-muted max-sm:w-full">
          Sort by
          <span className="relative max-sm:flex-1">
          <select
            className={`${input} cursor-pointer appearance-none pr-10 font-medium`}
            value={sort}
            onChange={(e) => changeSort(e.target.value as LinkSort)}
          >
            {SORTS.map((o) => (
              <option key={o.value} value={o.value}>
                {o.label}
              </option>
            ))}
          </select>
          <ChevronDown className="pointer-events-none absolute top-1/2 right-3.5 size-4 -translate-y-1/2" aria-hidden="true" />
          </span>
        </label>
      </div>

      {tagChips.length > 0 && (
        <div className="flex flex-wrap items-center gap-1.5" role="group" aria-label="Filter by tag">
          <span className="mr-1 text-[0.8125rem] font-medium text-muted">Tags</span>
          {tagChips.map((t) => (
            <TagFilterChip key={t.name} tag={t.name} count={t.links} pressed={tag === t.name} onToggle={() => toggleTag(t.name)} />
          ))}
        </div>
      )}

      {error && (
        <p className={errorBox} role="alert">
          {error}
        </p>
      )}

      <div className={`${card} overflow-hidden max-xl:overflow-visible max-xl:rounded-none max-xl:bg-transparent max-xl:shadow-none`}>
        <div className="flex items-center justify-between gap-3 py-4 pr-5 pl-6 max-xl:px-0 max-xl:pt-0">
          <h2 className="flex items-center gap-2 text-base font-bold tracking-[-0.01em]">
            {STATUSES.find((s) => s.value === status)!.heading}
            {data && (
              <span className="rounded-full bg-subtle px-2 py-px text-xs font-medium text-muted">{data.total}</span>
            )}
          </h2>
          <button
            type="button"
            className={iconButton}
            onClick={() => void load()}
            disabled={loading}
            aria-label={loading ? "Loading…" : "Refresh"}
            data-tip="Refresh"
          >
            <RefreshCw className={loading ? "animate-spin motion-reduce:animate-none" : undefined} />
          </button>
        </div>

        {selected.size > 0 && (
          <div
            className="flex flex-wrap items-center gap-2 border-t border-line bg-subtle px-5 py-2 text-[0.8125rem] max-xl:mb-3 max-xl:rounded-xl max-xl:border-0 max-xl:px-3"
            role="region"
            aria-label="Selected links"
          >
            <span className="mr-auto font-medium" aria-live="polite">
              {selected.size} selected
            </span>
            <button type="button" className={button("default", "sm")} onClick={() => void copySelected()} disabled={bulkBusy}>
              <Copy />
              Copy links
            </button>
            <button type="button" className={button("default", "sm")} onClick={() => downloadLinksCsv([...selected.values()])} disabled={bulkBusy}>
              <Download />
              Export CSV
            </button>
            <button type="button" className={button("default", "sm")} onClick={() => void removeSelected()} disabled={bulkBusy}>
              <Trash2 />
              Delete
            </button>
            <button type="button" className={iconButton} onClick={() => setSelected(new Map())} aria-label="Clear selection" data-tip="Clear selection">
              <X />
            </button>
          </div>
        )}

        {!data && loading && <TableSkeleton />}

        {data &&
          data.items.length === 0 &&
          !loading &&
          (filtered ? (
            <EmptyState
              plain
              icon={<SearchX />}
              title={
                q
                  ? `No ${status === "all" ? "" : `${status} `}links${tag ? ` tagged “${tag}”` : ""} match “${q}”.`
                  : tag
                    ? `No ${status === "all" ? "" : `${status} `}links tagged “${tag}”.`
                    : `No ${status} links.`
              }
              description="Try another search, or show every link."
              action={
                <button type="button" className={button("default", "md")} onClick={clearFilters}>
                  Clear search and filter
                </button>
              }
            />
          ) : (
            <EmptyState
              plain
              icon={<Link2 />}
              title="No links yet"
              description="Links you create appear here, with their short URL, clicks and expiry. Paste your first long URL on the home page to start."
              action={
                <AppLink href={`${PAGES.home}#shorten`} className={button("primary", "md")}>
                  <Plus />
                  Create a link
                </AppLink>
              }
            />
          ))}

        {data && data.items.length > 0 && (
          <table className="w-full table-fixed border-collapse text-sm max-xl:block">
            <thead className="max-xl:hidden">
              <tr>
                <th className={`${th} w-10 pr-0!`}>
                  <input
                    type="checkbox"
                    className="size-4 accent-accent"
                    aria-label="Select all links on this page"
                    checked={pageAll}
                    ref={(el) => {
                      if (el) el.indeterminate = pageSome && !pageAll;
                    }}
                    onChange={(e) => togglePage(e.target.checked)}
                  />
                </th>
                <th className={`${th} w-44`}>Short link</th>
                <th className={th}>Destination</th>
                <th className={`${th} w-20 text-right`}>Clicks</th>
                <th className={`${th} w-32 max-[90rem]:hidden`}>Created</th>
                <th className={`${th} w-44`}>Status</th>
                <th className={`${th} w-58`}>
                  <span className="sr-only">Actions</span>
                </th>
              </tr>
            </thead>
            <tbody className="max-xl:grid max-xl:gap-3 md:max-xl:grid-cols-2">
              {data.items.map((link) => {
                const expired = isExpired(link);
                return (
                  <tr
                    key={link.code}
                    className={`transition-colors xl:border-b xl:border-line xl:last:border-b-0 xl:hover:bg-hover/60 max-xl:grid max-xl:grid-cols-[minmax(0,1fr)_auto] max-xl:grid-rows-[auto_1fr_auto_auto] max-xl:gap-x-3 max-xl:gap-y-2 max-xl:rounded-2xl max-xl:bg-surface max-xl:px-4 max-xl:pt-4 max-xl:pb-2 max-xl:shadow-card ${
                      deleting === link.code ? "opacity-50" : ""
                    }`}
                  >
                    <td className={`${td} w-10 pr-0! max-xl:z-10 max-xl:col-start-1 max-xl:row-start-4 max-xl:w-fit max-xl:self-center`}>
                      <label className="flex cursor-pointer items-center gap-2">
                        <input
                          type="checkbox"
                          className="size-4 accent-accent"
                          aria-label={`Select /${link.code}`}
                          checked={selected.has(link.code)}
                          onChange={() => toggle(link)}
                        />
                        <span className="text-xs text-muted max-[22rem]:hidden xl:hidden" aria-hidden>
                          Select
                        </span>
                      </label>
                    </td>
                    <td className={`${td} truncate max-xl:col-start-1 max-xl:row-start-1`}>
                      <a
                        href={link.shortUrl}
                        target="_blank"
                        rel="noreferrer"
                        className={`text-[0.9375rem] font-semibold underline-offset-4 hover:underline ${expired ? "text-muted" : "text-accent-text"}`}
                        title={link.shortUrl}
                      >
                        /{link.code}
                      </a>
                      {link.hasPassword && (
                        <span className="ml-1.5 inline-flex align-middle text-muted" title="Needs a password to open">
                          <Lock className="size-3.5" aria-hidden="true" />
                          <span className="sr-only">(needs a password)</span>
                        </span>
                      )}
                    </td>
                    <td className={`${td} text-muted max-xl:col-span-2 max-xl:row-start-2 max-xl:text-[0.8125rem]`}>
                      <div className="truncate" title={link.url}>
                        {link.url}
                      </div>
                      {link.tags.length > 0 && (
                        <ul className="mt-1 flex flex-wrap gap-1" aria-label={`Tags of /${link.code}`}>
                          {link.tags.map((t) => (
                            <li key={t} className="min-w-0">
                              <button
                                type="button"
                                onClick={() => toggleTag(t)}
                                aria-pressed={tag === t}
                                aria-label={tag === t ? `Stop filtering by tag ${t}` : `Show links tagged ${t}`}
                                className={`inline-flex max-w-full cursor-pointer items-center rounded-full px-2 py-px text-xs font-medium transition-colors ${focusRing} ${
                                  tag === t ? "bg-accent text-on-accent" : "bg-accent-soft text-accent-text hover:bg-accent/15"
                                }`}
                              >
                                <span className="truncate">{t}</span>
                              </button>
                            </li>
                          ))}
                        </ul>
                      )}
                    </td>
                    <td className={`${td} text-right font-medium max-xl:col-start-2 max-xl:row-start-1 max-xl:text-[0.8125rem] max-xl:font-normal max-xl:text-muted`}>
                      <span>{link.clicks}</span>
                      <span className="xl:hidden"> {link.clicks === 1 ? "click" : "clicks"}</span>
                    </td>
                    <td className={`${td} whitespace-nowrap text-muted max-[90rem]:hidden`} title={formatDateTime(link.createdAt)}>
                      {formatRelative(link.createdAt)}
                    </td>
                    <td className={`${td} max-xl:col-span-2 max-xl:row-start-3`}>
                      <Status link={link} />
                    </td>
                    <td className={`${td} max-xl:col-span-2 max-xl:col-start-1 max-xl:row-start-4 max-xl:-mr-2 max-xl:justify-self-end`}>
                      <div className="flex justify-end gap-0.5">
                        <CopyButton text={link.shortUrl} iconOnly label="Copy link" ariaLabel={`Copy ${displayUrl(link.shortUrl)}`} />
                        <button
                          type="button"
                          className={iconButton}
                          onClick={() => setStatsFor(link)}
                          aria-label={`Stats for /${link.code}`}
                          data-tip="Stats"
                        >
                          <ChartColumn />
                        </button>
                        {expired ? (
                          // The server no longer serves an expired link's QR code.
                          <button type="button" className={iconButton} disabled aria-label={`QR code for /${link.code} (expired)`}>
                            <QrCode />
                          </button>
                        ) : (
                          <a
                            className={iconButton}
                            href={link.qrCodeUrl}
                            target="_blank"
                            rel="noreferrer"
                            aria-label={`QR code for /${link.code}`}
                            data-tip="QR code"
                          >
                            <QrCode />
                          </a>
                        )}
                        <button
                          type="button"
                          className={iconButton}
                          onClick={() => setEditing(link)}
                          aria-label={`Edit /${link.code}`}
                          data-tip="Edit"
                        >
                          <Pencil />
                        </button>
                        <button
                          type="button"
                          className={`${iconButton} hover:not-disabled:text-danger`}
                          onClick={() => void remove(link.code)}
                          disabled={deleting === link.code}
                          aria-label={`Delete /${link.code}`}
                          data-tip="Delete"
                        >
                          <Trash2 />
                        </button>
                      </div>
                    </td>
                  </tr>
                );
              })}
            </tbody>
          </table>
        )}
      </div>

      {statsFor && <StatsDialog api={api} link={statsFor} onClose={closeStats} onUnauthorized={onUnauthorized} />}
      {editing && <EditLinkDialog api={api} link={editing} onClose={closeEdit} onSaved={saved} onUnauthorized={onUnauthorized} />}

      {data && totalPages > 1 && (
        <Pager page={page} totalPages={totalPages} onPage={setPage} range={`${first}–${lastShown} of ${data.total}`} />
      )}
    </section>
  );
}

/** Previous / Next with where you are. */
export function Pager({ page, totalPages, onPage, range }: { page: number; totalPages: number; onPage: (page: number) => void; range?: string }) {
  return (
    <nav className="flex items-center justify-between gap-3 text-[0.8125rem]" aria-label="Pages">
      <span className="text-muted max-sm:hidden">{range}</span>
      <div className="flex items-center gap-3 max-sm:w-full max-sm:justify-between">
        <button type="button" className={button("default", "sm")} onClick={() => onPage(page - 1)} disabled={page <= 1}>
          <ChevronLeft />
          Previous
        </button>
        <span className="text-muted">
          Page {page} of {totalPages}
        </span>
        <button type="button" className={button("default", "sm")} onClick={() => onPage(page + 1)} disabled={page >= totalPages}>
          Next
          <ChevronRight />
        </button>
      </div>
    </nav>
  );
}

function TableSkeleton() {
  return (
    <div className="grid divide-y divide-line border-t border-line max-xl:gap-3 max-xl:divide-y-0 max-xl:border-0" role="status" aria-label="Loading links">
      {Array.from({ length: 5 }, (_, i) => (
        <div key={i} className="flex items-center gap-6 px-5 py-4 max-xl:rounded-xl max-xl:bg-surface max-xl:shadow-card">
          <Skeleton className="h-4 w-24" />
          <Skeleton className="h-4 flex-1" />
          <Skeleton className="h-4 w-10 max-xl:hidden" />
          <Skeleton className="h-5 w-16 rounded-full" />
        </div>
      ))}
    </div>
  );
}
