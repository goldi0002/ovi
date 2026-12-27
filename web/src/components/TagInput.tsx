import { Tag, X } from "lucide-react";
import { useEffect, useState, type KeyboardEvent } from "react";
import { addTags, TAG_LIMITS, TAG_RULE } from "../tags";
import { fieldError, focusRing, hint } from "../ui";

interface Props {
  id: string;
  tags: string[];
  onChange: (tags: string[]) => void;
  /** A message from the server about the tags. */
  error?: string;
  disabled?: boolean;
  /**
   * Told whether text is typed but not added. Leaving the field adds a valid tag, so by the time the form is submitted
   * this means the text can't be a tag: the form should stop and let the person fix it rather than drop it.
   */
  onPendingChange?: (pending: boolean) => void;
}

/** A small label on a link. With `onRemove` it carries a remove button. */
export function TagChip({ tag, onRemove, disabled }: { tag: string; onRemove?: () => void; disabled?: boolean }) {
  return (
    <span className="inline-flex max-w-full items-center gap-1 rounded-full bg-accent-soft py-0.5 pr-1 pl-2 text-xs font-medium text-accent-text">
      <span className="truncate">{tag}</span>
      {onRemove && (
        <button
          type="button"
          className={`inline-grid size-4 cursor-pointer place-items-center rounded-full hover:bg-accent/15 disabled:cursor-not-allowed ${focusRing}`}
          onClick={onRemove}
          disabled={disabled}
          aria-label={`Remove tag ${tag}`}
        >
          <X className="size-3" aria-hidden="true" />
        </button>
      )}
    </span>
  );
}

/**
 * Adds and removes a link's tags. Enter, a comma or leaving the field adds what was typed; Backspace in an empty field
 * removes the last tag. Tags are lowercased and kept sorted, like the server stores them.
 */
export function TagInput({ id, tags, onChange, error, disabled, onPendingChange }: Props) {
  const [draft, setDraft] = useState("");
  const [localError, setLocalError] = useState<string | null>(null);
  const shownError = localError ?? error;
  const full = tags.length >= TAG_LIMITS.count;
  const pending = draft.trim() !== "";

  useEffect(() => {
    onPendingChange?.(pending);
  }, [pending, onPendingChange]);

  /** Adds the draft; returns false (and says why) when it can't be added. */
  function commit(): boolean {
    if (!draft.trim()) return true;
    const result = addTags(tags, draft);
    setLocalError(result.error);
    if (result.error) return false;
    onChange(result.tags);
    setDraft("");
    return true;
  }

  function onKeyDown(e: KeyboardEvent<HTMLInputElement>) {
    if (e.key === "Enter" || e.key === ",") {
      // Enter must not submit the form while a tag is being typed.
      if (draft.trim() || e.key === ",") e.preventDefault();
      commit();
    } else if (e.key === "Backspace" && draft === "" && tags.length > 0) {
      onChange(tags.slice(0, -1));
    }
  }

  return (
    <div className="grid gap-1.5">
      <div
        className={`flex min-h-10 flex-wrap items-center gap-1.5 rounded-[20px] px-3 py-1.5 pointer-coarse:min-h-11 focus-within:ring-[3px] focus-within:ring-accent/25 ${
          disabled ? "bg-subtle" : "bg-field"
        } ${shownError ? "shadow-[inset_0_0_0_1px_var(--color-danger)]" : "shadow-field focus-within:shadow-[inset_0_0_0_1px_var(--color-accent)]"}`}
      >
        <Tag className="ml-1 size-3.5 shrink-0 text-placeholder" aria-hidden="true" />
        {tags.length > 0 && (
          <ul className="flex min-w-0 flex-wrap gap-1.5" aria-label="Added tags">
            {tags.map((t) => (
              <li key={t} className="flex min-w-0">
                <TagChip tag={t} disabled={disabled} onRemove={() => onChange(tags.filter((x) => x !== t))} />
              </li>
            ))}
          </ul>
        )}
        <input
          id={id}
          type="text"
          value={draft}
          onChange={(e) => {
            setDraft(e.target.value);
            setLocalError(null);
          }}
          onKeyDown={onKeyDown}
          onBlur={() => void commit()}
          placeholder={full ? "" : tags.length ? "Add another" : "e.g. work, launch"}
          disabled={disabled}
          maxLength={200}
          autoComplete="off"
          autoCapitalize="none"
          spellCheck={false}
          aria-invalid={shownError ? true : undefined}
          aria-describedby={`${id}-note`}
          className="h-6 min-w-24 flex-1 bg-transparent text-sm max-sm:text-base font-normal text-ink outline-none placeholder:text-placeholder disabled:cursor-not-allowed"
        />
      </div>
      {shownError ? (
        <span id={`${id}-note`} className={fieldError} role="alert">
          {shownError}
        </span>
      ) : (
        <span id={`${id}-note`} className={hint}>
          {full ? `That's the most a link can have (${TAG_LIMITS.count}).` : `${TAG_RULE} Press Enter or comma to add.`}
        </span>
      )}
    </div>
  );
}
