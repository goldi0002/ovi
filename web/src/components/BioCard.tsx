import { ArrowDown, ArrowUp, ExternalLink, LayoutList, Pencil, Plus, Trash2 } from "lucide-react";
import { useCallback, useEffect, useState, type FormEvent } from "react";
import { ApiError, BIO_LIMITS, type BioPage, type BioPageInput, type OviApi } from "../api";
import { completeUrl } from "../url";
import { button, card, errorBox, field, fieldError, focusRing, hint, iconButton, input } from "../ui";
import { CopyButton } from "./CopyButton";
import { useConfirm } from "./ui/Confirm";
import { Dialog } from "./ui/Dialog";
import { Skeleton } from "./ui/primitives";
import { useToast } from "./ui/Toast";

/** The signed-in user's link-in-bio page: one short address that opens a small page of their links. */
export function BioCard({ api, onUnauthorized }: { api: OviApi; onUnauthorized: () => void }) {
  const [page, setPage] = useState<BioPage | null | undefined>(undefined);
  const [error, setError] = useState<string | null>(null);
  const [editing, setEditing] = useState(false);
  const confirm = useConfirm();
  const notify = useToast();

  const fail = useCallback(
    (err: unknown, fallback: string) => {
      if (err instanceof ApiError && err.status === 401) onUnauthorized();
      else setError(err instanceof ApiError ? err.message : fallback);
    },
    [onUnauthorized],
  );

  useEffect(() => {
    let current = true;
    api
      .bioPage()
      .then((p) => current && setPage(p))
      .catch((err) => current && fail(err, "Couldn't load your page."));
    return () => {
      current = false;
    };
  }, [api, fail]);

  async function remove() {
    const ok = await confirm({
      title: "Delete your link-in-bio page?",
      message: "The page and its address stop working and the click counts are lost. You can make a new page later.",
      confirmLabel: "Delete page",
      destructive: true,
    });
    if (!ok) return;
    try {
      await api.deleteBioPage();
      setPage(null);
      setError(null);
      notify("Page deleted");
    } catch (err) {
      if (err instanceof ApiError && err.status === 404) setPage(null);
      else fail(err, "Couldn't delete the page.");
    }
  }

  const total = page?.entries.reduce((sum, e) => sum + e.clicks, 0) ?? 0;

  return (
    <section className={`${card} grid gap-4 p-5 sm:p-6`} aria-label="Link in bio">
      <div className="flex flex-wrap items-start justify-between gap-3">
        <div className="min-w-0">
          <h2 className="flex items-center gap-2 text-sm font-semibold">
            <LayoutList className="size-4 text-muted" aria-hidden="true" />
            Link in bio
          </h2>
          <p className="mt-1 text-[0.8125rem] text-muted">One short address that opens a small page of your links, for profiles that allow only one link. Each link's clicks are counted.</p>
        </div>
        {page !== undefined && (
          <button type="button" className={button(page ? "default" : "primary", "md", "max-sm:w-full")} onClick={() => setEditing(true)}>
            {page ? <Pencil /> : <Plus />}
            {page ? "Edit page" : "Create page"}
          </button>
        )}
      </div>

      {error && (
        <p className={errorBox} role="alert">
          {error}
        </p>
      )}

      {page === undefined ? (
        !error && <Skeleton className="h-16 w-full" />
      ) : page === null ? (
        <p className="rounded-lg bg-subtle px-3.5 py-3 text-[0.8125rem] text-muted">No page yet. Pick an address, add up to {BIO_LIMITS.entries} links and share the one address.</p>
      ) : (
        <>
          <div className="flex flex-wrap items-center gap-x-3 gap-y-2 rounded-lg bg-subtle px-3.5 py-3">
            <a href={page.pageUrl} target="_blank" rel="noopener noreferrer" className={`min-w-0 flex-1 truncate rounded text-sm font-medium text-accent-text hover:underline ${focusRing}`}>
              {page.pageUrl.replace(/^https?:\/\//, "")}
              <ExternalLink className="ml-1 inline size-3.5 align-[-2px]" aria-hidden="true" />
              <span className="sr-only"> (opens in a new tab)</span>
            </a>
            <CopyButton text={page.pageUrl} label="Copy link" ariaLabel="Copy page link" size="sm" />
          </div>
          <ul className="grid divide-y divide-line rounded-lg border border-line" aria-label="Links on your page">
            {page.entries.map((entry) => (
              <li key={entry.id} className="flex items-center gap-x-4 px-3.5 py-2.5">
                <div className="min-w-0 flex-1">
                  <p className="truncate text-sm font-medium" title={entry.label}>
                    {entry.label}
                  </p>
                  <p className="truncate text-xs text-muted" title={entry.url}>
                    {entry.url}
                  </p>
                </div>
                <p className="shrink-0 text-xs text-muted">
                  {entry.clicks} {entry.clicks === 1 ? "click" : "clicks"}
                </p>
              </li>
            ))}
          </ul>
          <div className="flex flex-wrap items-center justify-between gap-2">
            <p className="text-xs text-muted">
              {total} {total === 1 ? "click" : "clicks"} on your links so far. The page isn't listed on search engines.
            </p>
            <button type="button" className={button("danger", "sm", "max-sm:w-full")} onClick={() => void remove()}>
              <Trash2 />
              Delete page
            </button>
          </div>
        </>
      )}

      {editing && (
        <BioEditor
          api={api}
          page={page ?? null}
          onClose={() => setEditing(false)}
          onUnauthorized={onUnauthorized}
          onSaved={(saved) => {
            setPage(saved);
            setEditing(false);
            notify("Page saved");
          }}
        />
      )}
    </section>
  );
}

interface Row {
  key: number;
  id?: number;
  label: string;
  url: string;
}

let nextKey = 1;
const blankRow = (): Row => ({ key: nextKey++, label: "", url: "" });

function BioEditor({
  api,
  page,
  onClose,
  onSaved,
  onUnauthorized,
}: {
  api: OviApi;
  page: BioPage | null;
  onClose: () => void;
  onSaved: (page: BioPage) => void;
  onUnauthorized: () => void;
}) {
  const [handle, setHandle] = useState(page?.handle ?? "");
  const [title, setTitle] = useState(page?.title ?? "");
  const [description, setDescription] = useState(page?.description ?? "");
  const [rows, setRows] = useState<Row[]>(() => (page ? page.entries.map((e) => ({ key: nextKey++, id: e.id, label: e.label, url: e.url })) : [blankRow()]));
  const [busy, setBusy] = useState(false);
  const [error, setError] = useState<string | null>(null);
  const [fieldErrors, setFieldErrors] = useState<Record<string, string[]>>({});

  const change = (key: number, patch: Partial<Row>) => setRows((list) => list.map((r) => (r.key === key ? { ...r, ...patch } : r)));
  const move = (index: number, by: -1 | 1) =>
    setRows((list) => {
      const next = [...list];
      const [row] = next.splice(index, 1);
      next.splice(index + by, 0, row!);
      return next;
    });

  async function submit(e: FormEvent) {
    e.preventDefault();
    const input: BioPageInput = {
      handle: handle.trim(),
      title: title.trim(),
      description: description.trim(),
      entries: rows.map((r) => ({ ...(r.id !== undefined ? { id: r.id } : {}), label: r.label.trim(), url: completeUrl(r.url) })),
    };
    setBusy(true);
    setError(null);
    setFieldErrors({});
    try {
      onSaved(await api.saveBioPage(input));
    } catch (err) {
      if (err instanceof ApiError && err.status === 401) onUnauthorized();
      else if (err instanceof ApiError && err.status === 400 && Object.keys(err.fieldErrors).length > 0) setFieldErrors(err.fieldErrors);
      else setError(err instanceof ApiError ? err.message : "Couldn't save the page.");
      setBusy(false);
    }
  }

  const problem = (name: string) => fieldErrors[name]?.[0];
  const errorId = (name: string) => `bio-${name.replace(/\W+/g, "-")}-error`;
  const describedBy = (name: string) => (problem(name) ? errorId(name) : undefined);
  const FieldError = ({ name }: { name: string }) =>
    problem(name) ? (
      <span id={errorId(name)} className={fieldError} role="alert">
        {problem(name)}
      </span>
    ) : null;

  return (
    <Dialog title={page ? "Edit your page" : "Create your page"} description="Visitors see this page when they open your address." onClose={onClose} size="lg">
      <form className="grid gap-4" onSubmit={(e) => void submit(e)} noValidate>
        <div className="grid gap-4 sm:grid-cols-2">
          <label className={field}>
            Address
            <span className="flex items-center gap-1.5">
              <span className="text-muted">/b/</span>
              <input
                className={input}
                value={handle}
                onChange={(e) => setHandle(e.target.value)}
                maxLength={BIO_LIMITS.handleMax}
                placeholder="ada"
                aria-label="Page address"
                autoComplete="off"
                autoCapitalize="none"
                spellCheck={false}
                aria-invalid={problem("handle") ? true : undefined}
                aria-describedby={describedBy("handle")}
              />
            </span>
            <FieldError name="handle" />
            <span className={hint}>3 to {BIO_LIMITS.handleMax} letters, digits, - or _.</span>
          </label>
          <label className={field}>
            Title
            <input
              className={input}
              value={title}
              onChange={(e) => setTitle(e.target.value)}
              maxLength={BIO_LIMITS.title}
              placeholder="Ada Lovelace"
              autoComplete="off"
              aria-invalid={problem("title") ? true : undefined}
              aria-describedby={describedBy("title")}
            />
            <FieldError name="title" />
          </label>
        </div>
        <label className={field}>
          <span>
            Description <span className="font-normal text-muted">(optional)</span>
          </span>
          <input
            className={input}
            value={description}
            onChange={(e) => setDescription(e.target.value)}
            maxLength={BIO_LIMITS.description}
            placeholder="Maths, engines and notes"
            autoComplete="off"
            aria-invalid={problem("description") ? true : undefined}
            aria-describedby={describedBy("description")}
          />
          <FieldError name="description" />
        </label>

        <fieldset className="grid gap-2">
          <legend className="mb-1 text-[0.8125rem] font-medium">Links</legend>
          {rows.map((row, i) => (
            <div key={row.key} className="grid grid-cols-[1fr_auto] items-start gap-2 rounded-lg border border-line p-2.5 sm:grid-cols-[1fr_1.4fr_auto]">
              <label className={`${field} col-span-2 sm:col-span-1`}>
                <span className="sr-only">Label for link {i + 1}</span>
                <input
                  className={input}
                  value={row.label}
                  onChange={(e) => change(row.key, { label: e.target.value })}
                  maxLength={BIO_LIMITS.label}
                  placeholder="Label, e.g. My blog"
                  aria-label={`Label for link ${i + 1}`}
                  autoComplete="off"
                  aria-invalid={problem(`entries[${i}].label`) ? true : undefined}
                  aria-describedby={describedBy(`entries[${i}].label`)}
                />
                <FieldError name={`entries[${i}].label`} />
              </label>
              <label className={`${field} col-span-2 sm:col-span-1`}>
                <span className="sr-only">Address for link {i + 1}</span>
                <input
                  className={input}
                  type="text"
                  inputMode="url"
                  autoCapitalize="none"
                  value={row.url}
                  onChange={(e) => change(row.key, { url: e.target.value })}
                  placeholder="https://example.com/"
                  aria-label={`Address for link ${i + 1}`}
                  autoComplete="off"
                  aria-invalid={problem(`entries[${i}].url`) ? true : undefined}
                  aria-describedby={describedBy(`entries[${i}].url`)}
                />
                <FieldError name={`entries[${i}].url`} />
              </label>
              <div className="col-span-2 flex justify-end gap-1 sm:col-span-1">
                <button type="button" className={iconButton} aria-label={`Move link ${i + 1} up`} data-tip="Move up" disabled={i === 0} onClick={() => move(i, -1)}>
                  <ArrowUp />
                </button>
                <button type="button" className={iconButton} aria-label={`Move link ${i + 1} down`} data-tip="Move down" disabled={i === rows.length - 1} onClick={() => move(i, 1)}>
                  <ArrowDown />
                </button>
                <button
                  type="button"
                  className={iconButton}
                  aria-label={`Remove link ${i + 1}`}
                  data-tip="Remove"
                  disabled={rows.length === 1}
                  onClick={() => setRows((list) => list.filter((r) => r.key !== row.key))}
                >
                  <Trash2 />
                </button>
              </div>
            </div>
          ))}
          <FieldError name="entries" />
          <button
            type="button"
            className={button("default", "sm", "justify-self-start max-sm:w-full")}
            disabled={rows.length >= BIO_LIMITS.entries}
            onClick={() => setRows((list) => [...list, blankRow()])}
          >
            <Plus />
            Add link
          </button>
          <p className={hint}>Up to {BIO_LIMITS.entries} links. Changing where a link goes starts its click count again.</p>
        </fieldset>

        {error && (
          <p className={errorBox} role="alert">
            {error}
          </p>
        )}
        {/* Stays in view while the list of links scrolls, so saving never means scrolling back down. */}
        <div className="sticky bottom-0 -mx-1 flex justify-end gap-2 border-t border-line bg-raised px-1 pt-3 pb-1 max-sm:grid max-sm:grid-cols-2">
          <button type="button" className={button("default", "md")} onClick={onClose}>
            Cancel
          </button>
          <button type="submit" className={button("primary", "md")} disabled={busy}>
            Save page
          </button>
        </div>
      </form>
    </Dialog>
  );
}
