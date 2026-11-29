/** The UTM campaign parameters Ovi can add to a destination before shortening it. */
export const UTM_FIELDS = [
  { key: "utm_source", label: "Source", placeholder: "newsletter" },
  { key: "utm_medium", label: "Medium", placeholder: "email" },
  { key: "utm_campaign", label: "Campaign", placeholder: "spring-sale" },
  { key: "utm_term", label: "Term", placeholder: "running shoes" },
  { key: "utm_content", label: "Content", placeholder: "header-button" },
] as const;

export type UtmKey = (typeof UTM_FIELDS)[number]["key"];
export type UtmValues = Record<UtmKey, string>;

export const EMPTY_UTM: UtmValues = { utm_source: "", utm_medium: "", utm_campaign: "", utm_term: "", utm_content: "" };

/** Whether any campaign tag has a value. */
export function hasUtm(values: UtmValues): boolean {
  return UTM_FIELDS.some(({ key }) => values[key].trim() !== "");
}

/** encodeURIComponent throws on a lone surrogate (a mangled paste); swap it for U+FFFD first. */
function wellFormed(value: string): string {
  return value.replace(/[\ud800-\udbff](?![\udc00-\udfff])|(?<![\ud800-\udbff])[\udc00-\udfff]/g, "\ufffd");
}

function decodeKey(pair: string): string {
  const raw = pair.split("=", 1)[0].replace(/\+/g, " ");
  try {
    return decodeURIComponent(raw);
  } catch {
    return raw;
  }
}

/**
 * Adds the filled-in campaign tags to a URL. Everything else is left exactly as typed: the rest of the query
 * string keeps its order and encoding, and the #fragment stays last. A tag that is already in the URL is
 * replaced, so none appears twice. A URL that isn't http(s) is returned unchanged; the server still has the final say.
 */
export function withUtm(url: string, values: UtmValues): string {
  const base = url.trim();
  const tags = UTM_FIELDS.map(({ key }) => [key, values[key].trim()] as const).filter(([, v]) => v !== "");
  if (tags.length === 0) return base;
  try {
    const parsed = new URL(base);
    if (parsed.protocol !== "http:" && parsed.protocol !== "https:") return base;
  } catch {
    return base;
  }

  const hashAt = base.indexOf("#");
  const fragment = hashAt === -1 ? "" : base.slice(hashAt);
  const beforeFragment = hashAt === -1 ? base : base.slice(0, hashAt);
  const queryAt = beforeFragment.indexOf("?");
  const path = queryAt === -1 ? beforeFragment : beforeFragment.slice(0, queryAt);
  const existing = queryAt === -1 ? [] : beforeFragment.slice(queryAt + 1).split("&").filter((pair) => pair !== "");

  const replaced = new Set<string>(tags.map(([key]) => key));
  const kept = existing.filter((pair) => !replaced.has(decodeKey(pair).toLowerCase()));
  const added = tags.map(([key, value]) => `${key}=${encodeURIComponent(wellFormed(value))}`);
  return `${path}?${[...kept, ...added].join("&")}${fragment}`;
}
