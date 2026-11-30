import { KeyRound, Plus, Trash2, TriangleAlert } from "lucide-react";
import { useCallback, useEffect, useState, type FormEvent } from "react";
import { ApiError, MAX_API_KEYS, type ApiKeyInfo, type CreatedApiKey, type OviApi } from "../api";
import { formatDateTime, formatRelative } from "../format";
import { AppLink, PAGES } from "../router";
import { button, card, errorBox, field, fieldError, focusRing, input } from "../ui";
import { CopyButton } from "./CopyButton";
import { useConfirm } from "./ui/Confirm";
import { Dialog } from "./ui/Dialog";
import { Skeleton } from "./ui/primitives";
import { useToast } from "./ui/Toast";

const NAME_MAX = 64;

/** Personal API keys: made here, shown once, revoked at any time. */
export function ApiKeysCard({ api, onUnauthorized }: { api: OviApi; onUnauthorized: () => void }) {
  const [keys, setKeys] = useState<ApiKeyInfo[] | null>(null);
  const [error, setError] = useState<string | null>(null);
  const [creating, setCreating] = useState(false);
  const [created, setCreated] = useState<CreatedApiKey | null>(null);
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
      .apiKeys()
      .then((list) => current && setKeys(list))
      .catch((err) => current && fail(err, "Couldn't load your API keys."));
    return () => {
      current = false;
    };
  }, [api, fail]);

  async function revoke(key: ApiKeyInfo) {
    const ok = await confirm({
      title: `Revoke “${key.name}”?`,
      message: "Anything using this key stops working at once. This can't be undone, but you can make a new key.",
      confirmLabel: "Revoke key",
      destructive: true,
    });
    if (!ok) return;
    try {
      await api.revokeApiKey(key.id);
      setKeys((list) => list?.filter((k) => k.id !== key.id) ?? null);
      setError(null);
      notify("Key revoked");
    } catch (err) {
      if (err instanceof ApiError && err.status === 404) setKeys((list) => list?.filter((k) => k.id !== key.id) ?? null);
      else fail(err, "Couldn't revoke the key.");
    }
  }

  const full = keys !== null && keys.length >= MAX_API_KEYS;

  return (
    <section className={`${card} grid gap-4 p-5 sm:p-6`} aria-label="API keys">
      <div className="flex flex-wrap items-start justify-between gap-3">
        <div className="min-w-0">
          <h2 className="flex items-center gap-2 text-sm font-semibold">
            <KeyRound className="size-4 text-muted" aria-hidden="true" />
            API keys
          </h2>
          <p className="mt-1 text-[0.8125rem] text-muted">
            Script your own links over HTTP. A key acts as you, for your own links only.{" "}
            <AppLink href={PAGES.apiDocs} className={`rounded font-medium text-accent-text underline-offset-2 hover:underline ${focusRing}`}>
              How to use it
            </AppLink>
          </p>
        </div>
        <button type="button" className={button("default", "md", "max-sm:w-full")} onClick={() => setCreating(true)} disabled={keys === null || full}>
          <Plus />
          Create key
        </button>
      </div>

      {error && (
        <p className={errorBox} role="alert">
          {error}
        </p>
      )}

      {keys === null ? (
        !error && <Skeleton className="h-12 w-full" />
      ) : keys.length === 0 ? (
        <p className="rounded-lg bg-subtle px-3.5 py-3 text-[0.8125rem] text-muted">No keys yet. Make one to use the API from a script, a CLI or another app.</p>
      ) : (
        <ul className="grid divide-y divide-line rounded-lg border border-line" aria-label="Your API keys">
          {keys.map((key) => (
            <li key={key.id} className="flex flex-wrap items-center gap-x-4 gap-y-2 px-3.5 py-3">
              <div className="min-w-0 flex-1">
                <p className="truncate text-sm font-medium" title={key.name}>
                  {key.name}
                </p>
                <p className="text-xs text-muted">
                  <code className="rounded bg-subtle px-1 py-0.5">{key.prefix}…</code> · Created <time dateTime={key.createdAt}>{formatDateTime(key.createdAt)}</time> ·{" "}
                  {key.lastUsedAt ? (
                    <>
                      Last used <time dateTime={key.lastUsedAt}>{formatRelative(key.lastUsedAt)}</time>
                    </>
                  ) : (
                    "Never used"
                  )}
                </p>
              </div>
              <button
                type="button"
                className={button("danger", "sm", "max-sm:w-full")}
                onClick={() => void revoke(key)}
                aria-label={`Revoke ${key.name}`}
              >
                <Trash2 />
                Revoke
              </button>
            </li>
          ))}
        </ul>
      )}
      {full && <p className="text-xs text-muted">You have {MAX_API_KEYS} keys, the most an account can have. Revoke one to make another.</p>}

      {creating && (
        <CreateKeyDialog
          api={api}
          onClose={() => setCreating(false)}
          onUnauthorized={onUnauthorized}
          onCreated={(made) => {
            setCreating(false);
            setCreated(made);
            setKeys((list) => [made.info, ...(list ?? [])]);
          }}
        />
      )}
      {created && <NewKeyDialog made={created} onClose={() => setCreated(null)} />}
    </section>
  );
}

function CreateKeyDialog({
  api,
  onClose,
  onCreated,
  onUnauthorized,
}: {
  api: OviApi;
  onClose: () => void;
  onCreated: (made: CreatedApiKey) => void;
  onUnauthorized: () => void;
}) {
  const [name, setName] = useState("");
  const [busy, setBusy] = useState(false);
  const [error, setError] = useState<string | null>(null);

  async function submit(e: FormEvent) {
    e.preventDefault();
    const trimmed = name.trim();
    if (!trimmed) {
      setError("Give the key a name, so you can tell it apart later.");
      return;
    }
    setBusy(true);
    setError(null);
    try {
      onCreated(await api.createApiKey(trimmed));
    } catch (err) {
      if (err instanceof ApiError && err.status === 401) onUnauthorized();
      else setError(err instanceof ApiError ? err.message : "Couldn't make the key.");
      setBusy(false);
    }
  }

  return (
    <Dialog title="Create an API key" description="Name it after what will use it." onClose={onClose}>
      <form className="grid gap-4" onSubmit={(e) => void submit(e)} noValidate>
        <label className={field}>
          Name
          <input
            className={input}
            value={name}
            onChange={(e) => setName(e.target.value)}
            maxLength={NAME_MAX}
            placeholder="CLI on my laptop"
            autoFocus
            autoComplete="off"
            aria-invalid={error ? true : undefined}
            aria-describedby={error ? "key-name-error" : undefined}
          />
          {error && (
            <span id="key-name-error" className={fieldError} role="alert">
              {error}
            </span>
          )}
        </label>
        <div className="flex justify-end gap-2 max-sm:grid max-sm:grid-cols-2">
          <button type="button" className={button("default", "md")} onClick={onClose}>
            Cancel
          </button>
          <button type="submit" className={button("primary", "md")} disabled={busy}>
            Create key
          </button>
        </div>
      </form>
    </Dialog>
  );
}

/** The one time the key is visible. Closing this dialog is the last chance to copy it. */
function NewKeyDialog({ made, onClose }: { made: CreatedApiKey; onClose: () => void }) {
  return (
    <Dialog title="Copy your new key" onClose={onClose} autoFocusClose={false}>
      <p className="flex items-start gap-2 rounded-lg bg-warning-soft px-3 py-2.5 text-[0.8125rem] text-warning">
        <TriangleAlert className="mt-0.5 size-4 shrink-0" aria-hidden="true" />
        <span>This is the only time the key is shown. Copy it now and keep it secret, like a password.</span>
      </p>
      <div className="grid gap-2">
        <p className="text-[0.8125rem] font-medium">{made.info.name}</p>
        <input className={`${input} font-mono`} readOnly value={made.key} aria-label="Your new API key" onFocus={(e) => e.currentTarget.select()} />
      </div>
      <div className="flex justify-end gap-2 max-sm:grid max-sm:grid-cols-2">
        <CopyButton text={made.key} label="Copy key" ariaLabel="Copy API key" size="md" primary />
        <button type="button" className={button("default", "md")} onClick={onClose}>
          Done
        </button>
      </div>
    </Dialog>
  );
}
