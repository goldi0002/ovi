import { ArrowRight, ChevronDown, CircleAlert, ClipboardPaste, Link as LinkIcon, SlidersHorizontal, Tags } from "lucide-react";
import { useCallback, useEffect, useRef, useState, type FormEvent } from "react";
import { ApiError, MAX_CLICK_LIMIT, MAX_PASSWORD_LENGTH, MIN_PASSWORD_LENGTH, type Link, type OviApi } from "../api";
import { isoToLocalInput, localInputToIso, parseClickLimit } from "../format";
import { button, errorBox, field, focusRing, hint, input, inputLarge } from "../ui";
import { completeUrl, looksLikeUrl } from "../url";
import { EMPTY_UTM, hasUtm, UTM_FIELDS, withUtm, type UtmKey, type UtmValues } from "../utm";
import { BulkShortenForm } from "./BulkShortenForm";
import { TagInput } from "./TagInput";
import { SegmentedControl, Spinner } from "./ui/primitives";

type Mode = "one" | "many";
const MODES: { value: Mode; label: string }[] = [
  { value: "one", label: "One link" },
  { value: "many", label: "Many links" },
];

interface Props {
  api: OviApi;
  signedIn: boolean;
  /** False while the session is still loading; the mode toggle waits for it. */
  ready: boolean;
  /** How long links made without signing in last. */
  anonymousLinkDays: number;
  onLogIn: () => void;
  onCreated: (link: Link) => void;
  /** A bulk batch was created, in input order. */
  onBulkCreated: (links: Link[]) => void;
  onUnauthorized: () => void;
  /** Told the URL as it is typed (the home page's hero shows it). */
  onUrlChange?: (url: string) => void;
  /** Starts with the campaign tags unfolded, for the page that is about them. */
  openCampaignTags?: boolean;
  /** Starts on "Many links", for the page that is about shortening in bulk. */
  startWithMany?: boolean;
}

/** The link another app shared to Ovi (the manifest's share target sends ?url= and ?text=), if there is one. */
export function sharedUrl(search: string): string {
  const params = new URLSearchParams(search);
  const found = /https?:\/\/[^\s]+/.exec(`${params.get("url") ?? ""} ${params.get("text") ?? ""}`);
  return found ? found[0] : "";
}

/** The latest expiry the server accepts without an account, as a datetime-local value. */
function anonymousMaxExpiry(days: number): string {
  return isoToLocalInput(new Date(Date.now() + days * 86_400_000).toISOString());
}

/** The longest destination the server accepts. Keep in step with LinkRules.MaxUrlLength (the server also checks the normalised form). */
const MAX_URL_LENGTH = 2048;

export function ShortenCard({ api, signedIn, ready, anonymousLinkDays, onLogIn, onCreated, onBulkCreated, onUnauthorized, onUrlChange, openCampaignTags = false, startWithMany = false }: Props) {
  const [mode, setMode] = useState<Mode>(startWithMany ? "many" : "one");
  const [bulkBusy, setBulkBusy] = useState(false);
  const onBusyChange = useCallback((busy: boolean) => setBulkBusy(busy), []);
  const [url, setUrl] = useState(() => sharedUrl(window.location.search));
  const [canPaste] = useState(() => typeof navigator.clipboard?.readText === "function");
  const [showOptions, setShowOptions] = useState(false);
  const [showUtm, setShowUtm] = useState(openCampaignTags);
  const [utm, setUtm] = useState<UtmValues>(EMPTY_UTM);
  const [customCode, setCustomCode] = useState("");
  const [expiresAt, setExpiresAt] = useState("");
  const [maxClicks, setMaxClicks] = useState("");
  const [password, setPassword] = useState("");
  const [tags, setTags] = useState<string[]>([]);
  const [tagDraftPending, setTagDraftPending] = useState(false);
  // Tags belong to an account; the admin API key has none, so the server would refuse them.
  const canTag = signedIn && !api.isAdmin;
  const [error, setError] = useState<string | null>(null);
  const [urlError, setUrlError] = useState(false);
  const [saving, setSaving] = useState(false);
  // Options that still count while the panel is folded away, so a typed password or tag is never a surprise.
  const optionsSet = signedIn ? [customCode.trim(), expiresAt, maxClicks.trim(), password, canTag && tags.length > 0].filter(Boolean).length : expiresAt ? 1 : 0;
  const urlRef = useRef<HTMLInputElement>(null);

  // Arriving at /#shorten (the "New link" buttons) puts the cursor in the box.
  useEffect(() => {
    if (window.location.hash === "#shorten") urlRef.current?.focus();
  }, []);

  useEffect(() => onUrlChange?.(url), [url, onUrlChange]);

  async function pasteFromClipboard() {
    try {
      const text = (await navigator.clipboard.readText()).trim();
      if (text) setUrl(text);
      urlRef.current?.focus();
    } catch {
      // The person declined the browser's paste prompt: they can still paste by hand.
    }
  }

  async function submit(e: FormEvent) {
    e.preventDefault();
    setError(null);
    setUrlError(false);
    if (!looksLikeUrl(url)) {
      setUrlError(true);
      setError("That doesn't look like a web address. Try something like example.com/page.");
      urlRef.current?.focus();
      return;
    }
    // Text left in the tag field that can't be a tag: let the person fix it rather than shorten without it.
    if (showOptions && canTag && tagDraftPending) {
      document.getElementById("shorten-tags")?.focus();
      return;
    }
    const tagged = showUtm && hasUtm(utm);
    const destination = tagged ? withUtm(completeUrl(url), utm) : completeUrl(url);
    // Only when tags were added; otherwise the server's own message is the one to show.
    if (tagged && destination.length > MAX_URL_LENGTH) {
      setError(`That link is ${destination.length} characters with the campaign tags added. The limit is ${MAX_URL_LENGTH}.`);
      return;
    }
    setSaving(true);
    try {
      const link = await api.create({
        url: destination,
        // Every option is sent even when the panel is folded away: dropping one silently would make a different link
        // from the one its maker set up (an open one, in the case of a password).
        customCode: (signedIn && customCode.trim()) || undefined,
        expiresAt: localInputToIso(expiresAt),
        maxClicks: signedIn ? parseClickLimit(maxClicks) : undefined,
        password: (signedIn && password) || undefined,
        tags: canTag && tags.length > 0 ? tags : undefined,
      });
      setUrl("");
      setCustomCode("");
      setExpiresAt("");
      setMaxClicks("");
      setPassword("");
      setTags([]);
      onCreated(link); // the campaign tags stay, since several links often share them
    } catch (err) {
      if (err instanceof ApiError && err.status === 401) {
        onUnauthorized();
        setError("You were signed out. Sign in again, or shorten without an account.");
      } else {
        setError(err instanceof ApiError ? err.message : "Couldn't shorten that link. Check your connection and try again.");
      }
    } finally {
      setSaving(false);
    }
  }

  return (
    <div className="grid gap-4">
      <div>
        <SegmentedControl
          label="How many links"
          options={MODES}
          value={mode}
          onChange={setMode}
          disabled={!ready || bulkBusy}
          className="max-sm:flex max-sm:w-full max-sm:[&>button]:flex-1"
        />
      </div>

      <div hidden={mode !== "many"}>
        <BulkShortenForm
          api={api}
          signedIn={signedIn}
          onLogIn={onLogIn}
          onCreated={onBulkCreated}
          onUnauthorized={onUnauthorized}
          onBusyChange={onBusyChange}
        />
      </div>

      <div hidden={mode !== "one"}>
        <form id="shorten" onSubmit={submit} aria-label="Create a short link" className="grid gap-3">
          <div className="flex gap-2.5 max-sm:flex-col">
            <label className="relative min-w-0 flex-1">
              <span className="sr-only">Long URL</span>
              <LinkIcon className="pointer-events-none absolute top-1/2 left-5 size-[18px] -translate-y-1/2 text-placeholder" aria-hidden="true" />
              <input
                ref={urlRef}
                // Not type="url": browsers refuse "example.com" there, and completeUrl adds what is missing.
                type="text"
                inputMode="url"
                autoCapitalize="none"
                autoCorrect="off"
                autoComplete="off"
                spellCheck={false}
                placeholder="Paste a long link"
                value={url}
                onChange={(e) => {
                  setUrl(e.target.value);
                  setUrlError(false);
                }}
                aria-invalid={urlError ? true : undefined}
                aria-describedby={urlError ? "shorten-error" : undefined}
                required
                maxLength={2048}
                className={`${inputLarge} text-ellipsis ${canPaste && !url ? "pr-[6.5rem]" : ""}`}
              />
              {canPaste && !url && (
                <button
                  type="button"
                  className={`absolute top-1/2 right-2 inline-flex h-10 -translate-y-1/2 cursor-pointer items-center gap-1.5 rounded-full px-3.5 text-[0.8125rem] font-medium text-accent-text hover:bg-accent-soft ${focusRing}`}
                  onClick={() => void pasteFromClipboard()}
                >
                  <ClipboardPaste className="size-3.5" aria-hidden="true" />
                  Paste
                </button>
              )}
            </label>
            <button className={button("primary", "lg", "h-14 min-w-44 text-base")} type="submit" disabled={saving}>
              {saving ? (
                <>
                  <Spinner />
                  Shortening…
                </>
              ) : (
                <>
                  Shorten URL
                  <ArrowRight />
                </>
              )}
            </button>
          </div>

          <div className="-mx-3 -my-1 flex flex-wrap items-center gap-x-1">
            <button
              type="button"
              className={`inline-flex cursor-pointer items-center gap-1.5 rounded-full px-3 py-1.5 text-left text-[0.8125rem] font-medium text-muted transition-colors hover:bg-hover hover:text-ink max-sm:py-2.5 ${focusRing}`}
              aria-expanded={showOptions}
              aria-controls="shorten-options"
              onClick={() => setShowOptions((v) => !v)}
            >
              <SlidersHorizontal className="size-3.5" aria-hidden="true" />
              Link options{" "}
              {optionsSet > 0 && !showOptions && <span className="rounded-full bg-accent-soft px-2 text-xs leading-5 text-accent-text">{optionsSet} set</span>}
              <ChevronDown className={`size-3.5 transition-transform duration-200 ${showOptions ? "rotate-180" : ""}`} aria-hidden="true" />
            </button>
            <button
              type="button"
              className={`inline-flex cursor-pointer items-center gap-1.5 rounded-full px-3 py-1.5 text-left text-[0.8125rem] font-medium text-muted transition-colors hover:bg-hover hover:text-ink max-sm:py-2.5 ${focusRing}`}
              aria-expanded={showUtm}
              aria-controls="shorten-utm"
              onClick={() => setShowUtm((v) => !v)}
            >
              <Tags className="size-3.5" aria-hidden="true" />
              Campaign tags
              <ChevronDown className={`size-3.5 transition-transform duration-200 ${showUtm ? "rotate-180" : ""}`} aria-hidden="true" />
            </button>
          </div>

          {showOptions && (
            <div id="shorten-options" className="grid animate-pop-in grid-cols-2 gap-4 rounded-xl bg-subtle/60 p-4 sm:p-5 max-sm:grid-cols-1">
              {signedIn && (
                <label className={field}>
                  <span>
                    Custom code <span className="font-normal text-muted">(optional)</span>
                  </span>
                  <span className={`flex min-w-0 items-center rounded-full shadow-field bg-field focus-within:shadow-[inset_0_0_0_1.5px_var(--color-accent)] focus-within:ring-[3px] focus-within:ring-accent/25`}>
                    <span className="pl-4 text-sm font-normal text-muted select-none" aria-hidden="true">
                      /
                    </span>
                    <input
                      type="text"
                      placeholder="my-link"
                      value={customCode}
                      onChange={(e) => setCustomCode(e.target.value)}
                      pattern="[A-Za-z0-9_\-]{3,32}"
                      aria-describedby="custom-code-hint"
                      title="3–32 letters, digits, - or _"
                      maxLength={32}
                      autoComplete="off"
                      spellCheck={false}
                      className="h-10 w-full min-w-0 rounded-r-full bg-transparent pr-4 pl-0.5 text-sm max-sm:text-base pointer-coarse:h-11 font-normal text-ink outline-none placeholder:text-placeholder"
                    />
                  </span>
                  <span id="custom-code-hint" className={hint}>
                    3–32 letters, digits, hyphens or underscores.
                  </span>
                </label>
              )}
              <label className={field}>
                <span>
                  Expires <span className="font-normal text-muted">(optional)</span>
                </span>
                <input
                  type="datetime-local"
                  value={expiresAt}
                  onChange={(e) => setExpiresAt(e.target.value)}
                  max={signedIn ? undefined : anonymousMaxExpiry(anonymousLinkDays)}
                  aria-describedby="expires-hint"
                  className={`${input} font-normal`}
                />
                <span id="expires-hint" className={hint}>
                  {signedIn ? "Leave empty to keep the link for good." : `At most ${anonymousLinkDays} days without an account.`}
                </span>
              </label>
              {signedIn ? (
                <>
                  <label className={field}>
                    <span>
                      Click limit <span className="font-normal text-muted">(optional)</span>
                    </span>
                    <input
                      type="text"
                      inputMode="numeric"
                      autoComplete="off"
                      maxLength={String(MAX_CLICK_LIMIT).length + 2}
                      placeholder="No limit"
                      value={maxClicks}
                      onChange={(e) => setMaxClicks(e.target.value)}
                      aria-describedby="max-clicks-hint"
                      className={`${input} font-normal`}
                    />
                    <span id="max-clicks-hint" className={hint}>
                      1 makes a one-time link. Link previews and bots don't use it up.
                    </span>
                  </label>
                  <label className={field}>
                    <span>
                      Password <span className="font-normal text-muted">(optional)</span>
                    </span>
                    <input
                      type="password"
                      value={password}
                      onChange={(e) => setPassword(e.target.value)}
                      minLength={MIN_PASSWORD_LENGTH}
                      maxLength={MAX_PASSWORD_LENGTH}
                      autoComplete="new-password"
                      aria-describedby="password-hint"
                      className={`${input} font-normal`}
                    />
                    <span id="password-hint" className={hint}>
                      {`Visitors must enter it before they are sent on. ${MIN_PASSWORD_LENGTH}–${MAX_PASSWORD_LENGTH} characters.`}
                    </span>
                  </label>
                  <div className={`${field} col-span-2 max-sm:col-span-1`}>
                    <label htmlFor="shorten-tags">
                      Tags <span className="font-normal text-muted">(optional)</span>
                    </label>
                    {canTag ? (
                      <TagInput id="shorten-tags" tags={tags} onChange={setTags} onPendingChange={setTagDraftPending} />
                    ) : (
                      <>
                        <input id="shorten-tags" type="text" disabled aria-describedby="shorten-tags-note" className={`${input} font-normal`} />
                        <span id="shorten-tags-note" className={hint}>
                          The admin key has no account to tag links for.
                        </span>
                      </>
                    )}
                  </div>
                </>
              ) : (
                <p className="self-center text-[0.8125rem] leading-relaxed text-muted">
                  <button type="button" className={`cursor-pointer rounded font-medium text-accent-text underline-offset-2 hover:underline ${focusRing}`} onClick={onLogIn}>
                    Sign in
                  </button>{" "}
                  to choose your own code, limit clicks, set a password and add tags.
                </p>
              )}
            </div>
          )}

          {showUtm && (
            <fieldset id="shorten-utm" className="grid animate-pop-in gap-4 rounded-xl bg-subtle/60 p-4 sm:p-5">
              <legend className="sr-only">Campaign tags</legend>
              <p className={hint}>Adds UTM parameters to the destination, so your analytics can tell where visitors came from. Empty fields are skipped.</p>
              <div className="grid grid-cols-3 gap-4 max-md:grid-cols-2 max-sm:grid-cols-1">
                {UTM_FIELDS.map(({ key, label, placeholder }) => (
                  <label key={key} className={field}>
                    <span>
                      {label} <span className="font-normal text-muted">({key})</span>
                    </span>
                    <input
                      type="text"
                      value={utm[key as UtmKey]}
                      onChange={(e) => setUtm((prev) => ({ ...prev, [key]: e.target.value }))}
                      placeholder={placeholder}
                      maxLength={200}
                      autoComplete="off"
                      spellCheck={false}
                      className={`${input} font-normal`}
                    />
                  </label>
                ))}
              </div>
              {hasUtm(utm) && url.trim() && (
                <p className={`${hint} break-all`}>
                  Will shorten: <span className="font-mono text-ink">{withUtm(completeUrl(url), utm)}</span>
                </p>
              )}
            </fieldset>
          )}

          {error && (
            <p id="shorten-error" className={`${errorBox} flex items-start gap-2`} role="alert">
              <CircleAlert className="mt-px size-4 shrink-0" aria-hidden="true" />
              <span>{error}</span>
            </p>
          )}

          {!signedIn && (
            <p className="text-[0.8125rem] text-muted">
              Links last {anonymousLinkDays} days without an account.{" "}
              <button type="button" className={`cursor-pointer rounded font-medium text-accent-text hover:underline underline-offset-2 ${focusRing}`} onClick={onLogIn}>
                Sign in
              </button>{" "}
              to keep them and see their clicks.
            </p>
          )}
        </form>
      </div>
    </div>
  );
}
