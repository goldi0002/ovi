/** Limits on a link's tags; the server enforces the same ones (LinkRules in the API). */
export const TAG_LIMITS = { count: 10, length: 32 } as const;

/** The rule as the person reads it. */
export const TAG_RULE = `Up to ${TAG_LIMITS.count} tags, each 1–${TAG_LIMITS.length} letters a–z, digits, - or _.`;

const TAG_PATTERN = new RegExp(`^[A-Za-z0-9_-]{1,${TAG_LIMITS.length}}$`);

/** A tag as the server stores it (trimmed, lowercase), or null when the server would refuse it. */
export function normalizeTag(typed: string): string | null {
  const t = typed.trim();
  return TAG_PATTERN.test(t) ? t.toLowerCase() : null;
}

/**
 * Adds what was typed (one tag, or several split by commas or spaces) to `tags`. Returns the new list, sorted and
 * without repeats, or an error message and the list unchanged.
 */
export function addTags(tags: string[], typed: string): { tags: string[]; error: string | null } {
  const parts = typed.split(/[\s,]+/).filter(Boolean);
  const next = new Set(tags);
  for (const part of parts) {
    const tag = normalizeTag(part);
    if (tag === null) return { tags, error: `“${part}” can't be a tag. Use 1–${TAG_LIMITS.length} letters a–z, digits, - or _.` };
    next.add(tag);
  }
  if (next.size > TAG_LIMITS.count) return { tags, error: `A link can have at most ${TAG_LIMITS.count} tags.` };
  return { tags: [...next].sort(), error: null };
}

/** True when two tag lists hold the same tags. */
export function sameTags(a: string[], b: string[]): boolean {
  if (a.length !== b.length) return false;
  const x = [...a].sort();
  const y = [...b].sort();
  return x.every((t, i) => t === y[i]);
}
