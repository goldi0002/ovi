// The extension's logic, kept free of the browser APIs so `node --test` can run it.
// The popup (popup.js) is the only file that touches the page, storage or the clipboard.

export const DEFAULT_SERVER = "https://getovi.link";

/** Expiry choices offered in the popup: label and number of days (null: never). */
export const EXPIRIES = [
  { label: "Never", days: null },
  { label: "1 day", days: 1 },
  { label: "7 days", days: 7 },
  { label: "30 days", days: 30 },
  { label: "1 year", days: 365 },
];

/**
 * The server's origin (no trailing slash), or an Error. Only https is accepted, except for this machine
 * (localhost or 127.0.0.1), because a key sent over plain http would be readable on the network.
 * Same rules as the command-line tool.
 */
export function parseServer(text) {
  let url;
  try {
    const typed = String(text ?? "").trim();
    // Browsers differ on odd input (Chrome turns spaces in a host name into %20 instead of failing), so refuse it here.
    if (/\s/.test(typed)) return new Error("Enter the server's web address, such as https://getovi.link.");
    // "getovi.link" is read as https://getovi.link. A scheme the user typed is kept, so http:// is still refused.
    url = new URL(/^[a-z][a-z0-9+.-]*:\/\//i.test(typed) ? typed : `https://${typed}`);
  } catch {
    return new Error("Enter the server's web address, such as https://getovi.link.");
  }
  if (!/^(\[[0-9a-f:.]+\]|[a-z0-9]([a-z0-9.-]*[a-z0-9])?)$/i.test(url.hostname))
    return new Error("Enter the server's web address, such as https://getovi.link.");
  const local = url.hostname === "localhost" || url.hostname === "127.0.0.1";
  if (url.protocol !== "https:" && !(url.protocol === "http:" && local))
    return new Error(url.protocol === "http:"
      ? "http:// would send your API key unencrypted. Use https://. (Only localhost may use http.)"
      : "Enter the server's web address, such as https://getovi.link.");
  if (url.username || url.password || url.search || url.hash || url.pathname !== "/")
    return new Error("Use just the site's address, without a path, query or login.");
  return url.origin;
}

/** The permission pattern that lets the extension call this server, e.g. "https://getovi.link/*". */
export function originPattern(origin) {
  return `${origin}/*`;
}

/** True for an address that can be shortened from a tab: only web pages. */
export function isShortenable(tabUrl) {
  try {
    const url = new URL(tabUrl);
    return url.protocol === "http:" || url.protocol === "https:";
  } catch {
    return false;
  }
}

/** The expiry as the API wants it (an ISO time), or null for never. */
export function expiryValue(days, now = new Date()) {
  if (days == null) return null;
  return new Date(now.getTime() + days * 86_400_000).toISOString();
}

/** One line (or a few) for a refusal, from the server's RFC 7807 body when it has one. */
export function errorText(status, body, retryAfter) {
  const lines = [];
  if (body && typeof body === "object") {
    if (body.errors && typeof body.errors === "object")
      for (const [field, messages] of Object.entries(body.errors))
        if (Array.isArray(messages)) for (const m of messages) lines.push(field === "url" ? String(m) : `${field}: ${m}`);
    if (lines.length === 0 && typeof body.title === "string" && body.title) lines.push(body.title);
  }
  if (lines.length === 0) lines.push(`The server answered ${status}.`);
  if (status === 401) lines.push("Check your API key in Settings.");
  if (status === 429 && retryAfter) lines.push(`Try again in ${retryAfter} s.`);
  return lines.join(" ");
}

/**
 * Shortens one URL. The key goes in the X-Api-Key header and nowhere else, cookies are not sent, and a
 * redirect is an error, so the key can't be handed to another site. Returns { shortUrl, code } or throws an Error
 * whose message is fit to show.
 */
export async function shorten(fetchFn, { server, key }, url, { customCode, days } = {}, now = new Date()) {
  const body = { url };
  if (customCode) body.customCode = customCode;
  const expiresAt = expiryValue(days ?? null, now);
  if (expiresAt) body.expiresAt = expiresAt;

  let response;
  try {
    response = await fetchFn(`${server}/api/links`, {
      method: "POST",
      headers: { "X-Api-Key": key, "Content-Type": "application/json", Accept: "application/json" },
      body: JSON.stringify(body),
      credentials: "omit",
      redirect: "error",
      cache: "no-store",
      referrerPolicy: "no-referrer",
    });
  } catch {
    throw new Error(`Can't reach ${new URL(server).host}. Check the address and your connection.`);
  }

  let data = null;
  try {
    data = await response.json();
  } catch {
    // Not JSON: errorText falls back to the status.
  }
  if (!response.ok) {
    const retry = Number.parseInt(response.headers?.get?.("Retry-After") ?? "", 10);
    throw new Error(errorText(response.status, data, Number.isFinite(retry) ? retry : undefined));
  }
  if (!data || typeof data.shortUrl !== "string") throw new Error("The server's answer wasn't what Ovi sends. Is the address an Ovi server?");
  return { shortUrl: data.shortUrl, code: data.code };
}
