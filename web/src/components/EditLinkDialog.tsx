import { useState, type FormEvent } from "react";
import { ApiError, MAX_CLICK_LIMIT, MAX_PASSWORD_LENGTH, MIN_PASSWORD_LENGTH, type Link, type OviApi, type UpdateLinkInput } from "../api";
import { isoToLocalInput, localInputToIso, parseClickLimit, usesLeftText } from "../format";
import { sameTags } from "../tags";
import { completeUrl } from "../url";
import { button, errorBox, field, fieldError, hint, input } from "../ui";
import { useToast } from "./ui/Toast";
import { Dialog } from "./ui/Dialog";
import { Spinner } from "./ui/primitives";
import { TagInput } from "./TagInput";

interface Props {
  api: OviApi;
  link: Link;
  onClose: () => void;
  onSaved: (link: Link) => void;
  onUnauthorized: () => void;
}

/**
 * Changes where a link goes, when it expires, how many times it can be used, its password and its tags. The short
 * code, clicks and stats stay the same.
 */
export function EditLinkDialog({ api, link, onClose, onSaved, onUnauthorized }: Props) {
  const originalExpiry = isoToLocalInput(link.expiresAt);
  const [url, setUrl] = useState(link.url);
  const [expiresAt, setExpiresAt] = useState(originalExpiry);
  const originalLimit = link.maxClicks === null ? "" : String(link.maxClicks);
  const [maxClicks, setMaxClicks] = useState(originalLimit);
  /** A new password to set; empty keeps the current one (or none). */
  const [password, setPassword] = useState("");
  const [removePassword, setRemovePassword] = useState(false);
  const originalTags = link.tags ?? [];
  const [tags, setTags] = useState<string[]>(originalTags);
  const [tagDraftPending, setTagDraftPending] = useState(false);
  const [fieldErrors, setFieldErrors] = useState<Record<string, string[]>>({});
  const [error, setError] = useState<string | null>(null);
  const [saving, setSaving] = useState(false);
  const notify = useToast();

  /** Only what changed, so an untouched expiry isn't re-sent (and re-checked) at minute precision. */
  function changes(): UpdateLinkInput {
    const input: UpdateLinkInput = {};
    if (completeUrl(url) !== link.url) input.url = completeUrl(url);
    if (expiresAt !== originalExpiry) {
      if (expiresAt) input.expiresAt = localInputToIso(expiresAt);
      else input.clearExpiry = true;
    }
    if (maxClicks.trim() !== originalLimit) {
      const limit = parseClickLimit(maxClicks);
      if (limit === undefined) input.clearMaxClicks = true;
      else input.maxClicks = limit;
    }
    if (password) input.password = password;
    else if (removePassword && link.hasPassword) input.clearPassword = true;
    if (!sameTags(tags, originalTags)) input.tags = tags;
    return input;
  }

  async function submit(e: FormEvent) {
    e.preventDefault();
    // Text left in the tag field that can't be a tag: keep the dialog open so it can be fixed, rather than drop it.
    if (tagDraftPending) {
      document.getElementById("edit-tags")?.focus();
      return;
    }
    const input = changes();
    if (Object.keys(input).length === 0) return onClose();
    setSaving(true);
    setError(null);
    setFieldErrors({});
    try {
      onSaved(await api.update(link.code, input));
      notify(`Saved /${link.code}`);
    } catch (err) {
      if (err instanceof ApiError && err.status === 401) return onUnauthorized();
      if (
        err instanceof ApiError &&
        (err.fieldErrors.url || err.fieldErrors.expiresAt || err.fieldErrors.maxClicks || err.fieldErrors.password || err.fieldErrors.tags)
      )
        setFieldErrors(err.fieldErrors);
      else setError(err instanceof ApiError ? err.message : "Couldn't save the link. Try again.");
      setSaving(false);
    }
  }

  const urlError = fieldErrors.url?.[0];
  const expiryError = fieldErrors.expiresAt?.[0];
  const limitError = fieldErrors.maxClicks?.[0];
  const usage = usesLeftText(link);
  const passwordError = fieldErrors.password?.[0];
  const passwordNote = removePassword
    ? "The password will be removed when you save, so the link opens straight away."
    : link.hasPassword
      ? "This link has a password. Type a new one to change it, or leave empty to keep it."
      : `Optional. Visitors must enter it before they are sent on. ${MIN_PASSWORD_LENGTH}–${MAX_PASSWORD_LENGTH} characters.`;
  const tagsError = fieldErrors.tags?.[0];

  return (
    <Dialog title={`Edit /${link.code}`} description="The short link and its clicks stay the same." onClose={onClose}>
        <form className="grid gap-4" onSubmit={submit} aria-label={`Edit /${link.code}`} noValidate>
          <label className={field}>
            <span>Destination URL</span>
            <input
              type="text"
              autoCapitalize="none"
              inputMode="url"
              autoComplete="off"
              spellCheck={false}
              value={url}
              onChange={(e) => setUrl(e.target.value)}
              maxLength={2048}
              aria-invalid={urlError ? true : undefined}
              aria-describedby={urlError ? "edit-url-error" : undefined}
              autoFocus
              className={`${input} font-normal`}
            />
            {urlError && (
              <span id="edit-url-error" className={fieldError}>
                {urlError}
              </span>
            )}
          </label>

          <div className={field}>
            <label htmlFor="edit-expires">
              Expires <span className="font-normal text-muted">(optional)</span>
            </label>
            <div className="flex gap-2">
              <input
                id="edit-expires"
                type="datetime-local"
                value={expiresAt}
                onChange={(e) => setExpiresAt(e.target.value)}
                aria-invalid={expiryError ? true : undefined}
                aria-describedby={expiryError ? "edit-expires-error" : "edit-expires-note"}
                className={`${input} font-normal`}
              />
              {expiresAt && (
                <button type="button" className={button("default", "md")} onClick={() => setExpiresAt("")}>
                  Never expire
                </button>
              )}
            </div>
            {expiryError ? (
              <span id="edit-expires-error" className={fieldError}>
                {expiryError}
              </span>
            ) : (
              <span id="edit-expires-note" className={hint}>
                Leave empty for a link that never expires.
              </span>
            )}
          </div>

          <div className={field}>
            <label htmlFor="edit-max-clicks">
              Click limit <span className="font-normal text-muted">(optional)</span>
            </label>
            <input
              id="edit-max-clicks"
              // Text, not number: a number box reads "1,000" or "1e" as empty, which would remove the limit.
              // Anything typed is sent, and the server explains what it accepts.
              type="text"
              inputMode="numeric"
              autoComplete="off"
              maxLength={String(MAX_CLICK_LIMIT).length + 2}
              placeholder="No limit"
              value={maxClicks}
              onChange={(e) => setMaxClicks(e.target.value)}
              aria-invalid={limitError ? true : undefined}
              aria-describedby={limitError ? "edit-max-clicks-error" : "edit-max-clicks-note"}
              className={`${input} font-normal`}
            />
            {limitError ? (
              <span id="edit-max-clicks-error" className={fieldError}>
                {limitError}
              </span>
            ) : (
              <span id="edit-max-clicks-note" className={hint}>
                {usage ? `${usage}. Uses already made count toward a new limit; leave empty to remove it.` : "Leave empty for no limit. 1 makes a one-time link."}
              </span>
            )}
          </div>

          <div className={field}>
            <label htmlFor="edit-password">{link.hasPassword ? "New password" : "Password"}</label>
            <div className="flex gap-2">
              <input
                id="edit-password"
                type="password"
                value={password}
                onChange={(e) => {
                  setPassword(e.target.value);
                  if (e.target.value) setRemovePassword(false);
                }}
                minLength={MIN_PASSWORD_LENGTH}
                maxLength={MAX_PASSWORD_LENGTH}
                autoComplete="new-password"
                aria-invalid={passwordError ? true : undefined}
                aria-describedby={passwordError ? "edit-password-error" : "edit-password-note"}
                className={`${input} font-normal`}
              />
              {link.hasPassword &&
                (removePassword ? (
                  <button type="button" className={button("default", "md")} onClick={() => setRemovePassword(false)}>
                    Keep password
                  </button>
                ) : (
                  <button
                    type="button"
                    className={button("default", "md")}
                    onClick={() => {
                      setPassword("");
                      setRemovePassword(true);
                    }}
                  >
                    Remove password
                  </button>
                ))}
            </div>
            {passwordError ? (
              <span id="edit-password-error" className={fieldError}>
                {passwordError}
              </span>
            ) : (
              <span id="edit-password-note" className={hint}>
                {passwordNote}
              </span>
            )}
          </div>

          {/* The admin API key has no account, so it can't tag links. */}
          {!api.isAdmin && (
            <div className={field}>
              <label htmlFor="edit-tags">
                Tags <span className="font-normal text-muted">(optional)</span>
              </label>
              <TagInput id="edit-tags" tags={tags} onChange={setTags} error={tagsError} onPendingChange={setTagDraftPending} />
            </div>
          )}

          {error && (
            <p className={errorBox} role="alert">
              {error}
            </p>
          )}

          <div className="flex justify-end gap-2 pt-1 max-sm:grid max-sm:grid-cols-2">
            <button type="button" className={button("default", "md")} onClick={onClose}>
              Cancel
            </button>
            <button type="submit" className={button("primary", "md", "min-w-20")} disabled={saving}>
              {saving && <Spinner />}
              {saving ? "Saving…" : "Save"}
            </button>
          </div>
        </form>
    </Dialog>
  );
}
