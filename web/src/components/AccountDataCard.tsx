import { Download, Trash2, TriangleAlert } from "lucide-react";
import { useState, type FormEvent } from "react";
import { ACCOUNT_EXPORT_URL, ApiError, type OviApi } from "../api";
import { button, card, errorBox, field, input } from "../ui";
import { Dialog } from "./ui/Dialog";

const CONFIRM_WORD = "delete";

/** Take your data with you, or delete the account. */
export function AccountDataCard({ api, onDeleted, onUnauthorized }: { api: OviApi; onDeleted: () => void; onUnauthorized: () => void }) {
  const [deleting, setDeleting] = useState(false);

  return (
    <section className={`${card} grid gap-4 p-5 sm:p-6`} aria-label="Your data">
      <div>
        <h2 className="text-sm font-semibold">Your data</h2>
        <p className="mt-1 text-[0.8125rem] text-muted">Download everything Ovi holds about your account, or delete it.</p>
      </div>
      <div className="flex flex-wrap gap-2">
        <a className={button("default", "md", "max-sm:w-full")} href={ACCOUNT_EXPORT_URL} download>
          <Download />
          Download my data
        </a>
        <button type="button" className={button("danger", "md", "max-sm:w-full")} onClick={() => setDeleting(true)}>
          <Trash2 />
          Delete account
        </button>
      </div>
      <p className="text-xs text-muted">
        The download is one JSON file: your account, API key names (never the keys), every link and each click's time, referring site, device and browser.
      </p>
      {deleting && <DeleteAccountDialog api={api} onClose={() => setDeleting(false)} onDeleted={onDeleted} onUnauthorized={onUnauthorized} />}
    </section>
  );
}

function DeleteAccountDialog({ api, onClose, onDeleted, onUnauthorized }: { api: OviApi; onClose: () => void; onDeleted: () => void; onUnauthorized: () => void }) {
  const [typed, setTyped] = useState("");
  const [busy, setBusy] = useState(false);
  const [error, setError] = useState<string | null>(null);
  const ready = typed.trim().toLowerCase() === CONFIRM_WORD;

  async function submit(e: FormEvent) {
    e.preventDefault();
    if (!ready || busy) return;
    setBusy(true);
    setError(null);
    try {
      await api.deleteAccount(CONFIRM_WORD);
      onDeleted();
    } catch (err) {
      if (err instanceof ApiError && err.status === 401) onUnauthorized();
      else setError(err instanceof ApiError ? err.message : "Couldn't delete the account.");
      setBusy(false);
    }
  }

  return (
    <Dialog
      size="sm"
      title="Delete your account?"
      onClose={onClose}
      icon={
        <span className="mb-3 grid size-10 place-items-center rounded-full bg-error-bg text-danger" aria-hidden="true">
          <TriangleAlert className="size-5" />
        </span>
      }
    >
      <form className="-mt-2 grid gap-4" onSubmit={(e) => void submit(e)} noValidate>
        <div className="grid gap-2 text-sm leading-relaxed text-muted">
          <p>This can't be undone. Right away:</p>
          <ul className="list-disc pl-5">
            <li>Your account and API keys are deleted, and every device is signed out.</li>
            <li>Your short links stop working, and where they pointed is erased along with their click history.</li>
            <li>Their codes stay reserved, so nobody can take one over.</li>
          </ul>
          <p>Want a copy first? Download your data before you go.</p>
        </div>
        <label className={field}>
          <span>
            Type <strong className="font-semibold text-ink">{CONFIRM_WORD}</strong> to confirm
          </span>
          <input className={input} value={typed} onChange={(e) => setTyped(e.target.value)} autoFocus autoComplete="off" spellCheck={false} />
        </label>
        {error && (
          <p className={errorBox} role="alert">
            {error}
          </p>
        )}
        <div className="flex justify-end gap-2 max-sm:grid max-sm:grid-cols-2">
          <button type="button" className={button("default", "md")} onClick={onClose}>
            Cancel
          </button>
          <button type="submit" className={button("danger-solid", "md")} disabled={!ready || busy}>
            Delete account
          </button>
        </div>
      </form>
    </Dialog>
  );
}
