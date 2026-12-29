export interface Link {
  code: string;
  shortUrl: string;
  qrCodeUrl: string;
  url: string;
  clicks: number;
  createdAt: string;
  lastClickedAt: string | null;
  expiresAt: string | null;
  /** How many times the link can be followed, or null for no limit (1 is a one-time link). */
  maxClicks: number | null;
  /** Uses left before the link stops working (0 once used up), or null when it has no limit. */
  usesLeft: number | null;
  /** Visitors must enter a password before they are redirected. The password itself is never sent back. */
  hasPassword: boolean;
  /** The owner's labels, lowercase and sorted. Empty for links that aren't the caller's own (tags are private). */
  tags: string[];
}

/** One of the caller's tags, with how many of their links carry it (GET /api/tags). */
export interface TagCount {
  name: string;
  links: number;
}

export interface Page<T> {
  items: T[];
  page: number;
  pageSize: number;
  total: number;
}

export interface NamedCount {
  name: string;
  clicks: number;
}

export interface LinkStats {
  code: string;
  /** Every click since the link was created. */
  totalClicks: number;
  days: number;
  clicksInRange: number;
  /** One entry per day (UTC, "YYYY-MM-DD"), oldest first. */
  daily: { date: string; clicks: number }[];
  referrers: NamedCount[];
  devices: NamedCount[];
  browsers: NamedCount[];
}

export type Provider = "google" | "github";

export interface Session {
  /** The signed-in account, or null. */
  user: { name: string; email: string | null; provider: Provider; isAdmin: boolean } | null;
  /** True for admins: the API key, or a signed-in user on the server's admin list. */
  admin: boolean;
  /** Sign-in providers turned on for this server. */
  providers: Provider[];
  /** How long links made without signing in last. */
  anonymousLinkDays: number;
}

/** The profile page: the account and totals for its links. */
export interface Profile {
  name: string;
  email: string | null;
  /** The provider of the latest sign-in. */
  provider: Provider;
  /** Every provider that opens this account. */
  signIns: Provider[];
  isAdmin: boolean;
  createdAt: string;
  lastLoginAt: string;
  /** Links not deleted, how many of them haven't expired, and the clicks on them. */
  links: number;
  activeLinks: number;
  totalClicks: number;
}

/** A personal API key as listed: never the key itself, only enough to tell keys apart. */
export interface ApiKeyInfo {
  id: number;
  name: string;
  /** The first characters of the key, e.g. "ovi_ab12". */
  prefix: string;
  createdAt: string;
  /** Rounded to the hour; null if it never worked. */
  lastUsedAt: string | null;
}

/** A new key: `key` is the whole secret, returned this once. */
export interface CreatedApiKey {
  info: ApiKeyInfo;
  key: string;
}

/** Everything Ovi holds about the account, as one JSON file. A plain link, so the browser downloads it with its cookie. */
export const ACCOUNT_EXPORT_URL = "/api/profile/export";

export const MAX_API_KEYS = 5;

/** Limits of a link-in-bio page; the server enforces them too. */
export const BIO_LIMITS = { entries: 20, title: 60, description: 200, label: 80, handleMin: 3, handleMax: 32 } as const;

/** One entry of the owner's page, with how often it was followed. */
export interface BioEntry {
  id: number;
  label: string;
  url: string;
  clicks: number;
}

/** The signed-in owner's link-in-bio page. */
export interface BioPage {
  handle: string;
  pageUrl: string;
  title: string;
  description: string | null;
  updatedAt: string;
  entries: BioEntry[];
}

/** What is sent to make or replace the page. An entry with an `id` keeps its click count. */
export interface BioPageInput {
  handle: string;
  title: string;
  description: string;
  entries: { id?: number; label: string; url: string }[];
}

/** A page as a visitor sees it: labels and the destination's site, never the destination. */
export interface PublicBioPage {
  handle: string;
  title: string;
  description: string | null;
  entries: { id: number; label: string; host: string }[];
}

export interface DailyCount {
  date: string;
  count: number;
}

export interface AdminOverview {
  users: number;
  blockedUsers: number;
  links: number;
  anonymousLinks: number;
  expiredLinks: number;
  deletedLinks: number;
  totalClicks: number;
  dailyClicks: DailyCount[];
  dailySignups: DailyCount[];
  /** How many reports are still open (not dismissed or actioned). */
  openReports: number;
  topLinks: { code: string; shortUrl: string; url: string; clicks: number; ownerName: string | null }[];
}

export interface AdminUser {
  id: number;
  name: string;
  email: string | null;
  emailVerified: boolean;
  provider: Provider;
  isAdmin: boolean;
  blockedAt: string | null;
  createdAt: string;
  lastLoginAt: string;
  links: number;
  clicks: number;
}

export interface AdminLink {
  link: Link;
  /** The account that made it; null for anonymous and API-key links. */
  owner: { id: number; name: string; email: string | null } | null;
  anonymous: boolean;
  /** The link's site is blocked (from the dashboard or the settings), so the link returns 410. */
  siteBlocked: boolean;
}

/** A site an admin blocked from the dashboard. */
export interface BlockedSite {
  id: number;
  /** The site's name: lowercase, with no "www" added. Its subdomains are blocked too. */
  host: string;
  reason: string | null;
  createdAt: string;
  /** The admin's name; null when the API key did it. */
  blockedBy: string | null;
}

/** GET /api/admin/blocked-sites. `configuredHosts` come from the Links__BlockedHosts setting and can't be changed here. */
export interface BlockedSites {
  items: BlockedSite[];
  configuredHosts: string[];
}

export type ReportReason = "phishing" | "malware" | "spam" | "other";
export type ReportResolution = "dismissed" | "actioned";

/** POST /api/reports (no sign-in needed). `link` is an Ovi code or a full short URL. */
export interface ReportLinkInput {
  link: string;
  reason: ReportReason;
  details?: string;
}

/** One link with open reports, as GET /api/admin/reports lists them. */
export interface AdminReport {
  code: string;
  shortUrl: string;
  url: string;
  owner: { id: number; name?: string | null; email: string | null } | null;
  anonymous: boolean;
  openReports: number;
  reasons: Record<ReportReason, number>;
  latestAt: string;
  /** The latest few non-empty details the reporters wrote. */
  details: string[];
  /** The link's site is already blocked. */
  siteBlocked: boolean;
}

/** "anonymous", "apikey", a user id, or "" for every link. */
export type OwnerFilter = string;

/** The shortest and longest link password the server accepts. Keep in step with LinkRules.MinPasswordLength and MaxPasswordLength. */
export const MIN_PASSWORD_LENGTH = 6;
export const MAX_PASSWORD_LENGTH = 128;

export interface CreateLinkInput {
  url: string;
  customCode?: string;
  expiresAt?: string;
  /** 1 to 1,000,000; signed-in users only. */
  maxClicks?: number;
  /** Visitors must enter this (6 to 128 characters) before they are redirected. Signed-in users only. */
  password?: string;
  /** Signed-in users only; see TAG_LIMITS in tags.ts. */
  tags?: string[];
}

/** POST /api/links/bulk: many links with random codes, all or nothing (signed-in users and the API key only). */
export interface BulkCreateLinksInput {
  /** At most 25 (fewer if the server's create budget is lower), in the order the results should come back. Send this or `items`. */
  urls?: string[];
  /** Like `urls`, with an optional custom code and expiry per link; errors come back as items[i].url, .customCode, .expiresAt. */
  items?: { url: string; customCode?: string; expiresAt?: string }[];
  /** One expiry for every link in the batch; leave out for links that never expire. */
  expiresAt?: string;
}

/** The 201 body of POST /api/links/bulk: one link per URL sent, in the same order. */
export interface BulkCreateLinksResponse {
  items: Link[];
}

/** Changes to a link; leave a field out to keep it. The code, clicks and stats never change. */
export interface UpdateLinkInput {
  url?: string;
  expiresAt?: string;
  /** Remove the expiry so the link never expires (can't be sent together with expiresAt). */
  clearExpiry?: boolean;
  /** A new click limit, 1 to 1,000,000; uses already made still count. */
  maxClicks?: number;
  /** Remove the click limit (and reset its count); can't be sent together with maxClicks. */
  clearMaxClicks?: boolean;
  /** Set or replace the password visitors must enter (6 to 128 characters). */
  password?: string;
  /** Remove the password so the link opens straight away (can't be sent together with password). */
  clearPassword?: boolean;
  /** Replaces the link's tags; an empty list removes them. Only the link's owner can change them. */
  tags?: string[];
}

/** Which links to list: every one, those still working, or those past their expiry. */
export type LinkStatus = "all" | "active" | "expired";

/** How to order the list: newest first, most clicked first, or soonest to expire first. */
export type LinkSort = "newest" | "clicks" | "expiring";

export interface LinkFilter {
  /** Matches the code or destination, ignoring case. */
  q?: string;
  status?: LinkStatus;
  sort?: LinkSort;
  /** Only links with this tag. */
  tag?: string;
}

/** An error from the API, with a readable message built from its problem-details body. */
export class ApiError extends Error {
  constructor(
    public readonly status: number,
    message: string,
    public readonly fieldErrors: Record<string, string[]> = {},
    /** True when the message is the server's own words (from the problem body), not a fallback. */
    public readonly fromServer = false,
  ) {
    super(message);
    this.name = "ApiError";
  }
}

interface ProblemDetails {
  title?: string;
  detail?: string;
  errors?: Record<string, string[]>;
}

async function toError(res: Response): Promise<ApiError> {
  let problem: ProblemDetails = {};
  try {
    problem = (await res.json()) as ProblemDetails;
  } catch {
    // Not JSON (e.g. a proxy error page); fall back to the status text.
  }
  const fieldErrors = problem.errors ?? {};
  const fieldMessages = Object.values(fieldErrors).flat();
  const serverMessage = fieldMessages[0] ?? problem.detail ?? problem.title;
  const message =
    serverMessage ?? (res.status === 429 ? "Too many requests. Wait a minute and try again." : res.status >= 500 ? `Ovi couldn't finish that (error ${res.status}). Try again in a moment.` : `Request failed (${res.status}).`);
  return new ApiError(res.status, message, fieldErrors, serverMessage !== undefined);
}

/**
 * The Ovi API. Requests carry the session cookie (signed-in users) and, for the admin, the API key.
 * X-Ovi-Request tells the server the request came from this app, not a form on another site.
 */
export class OviApi {
  constructor(
    private readonly apiKey: string | null = null,
    private readonly baseUrl = "",
  ) {}

  /** Whether this client acts as the admin. */
  get isAdmin(): boolean {
    return this.apiKey !== null;
  }

  private async request<T>(path: string, init: RequestInit = {}): Promise<T> {
    const res = await fetch(`${this.baseUrl}${path}`, {
      ...init,
      credentials: "same-origin",
      headers: {
        "X-Ovi-Request": "1",
        ...(this.apiKey ? { "X-Api-Key": this.apiKey } : {}),
        ...(init.body ? { "Content-Type": "application/json" } : {}),
        ...init.headers,
      },
    });
    if (!res.ok) throw await toError(res);
    // 204 and 202 (a report was accepted) have no body.
    return (res.status === 204 || res.status === 202 ? undefined : await res.json()) as T;
  }

  session(): Promise<Session> {
    return this.request("/api/session");
  }

  profile(): Promise<Profile> {
    return this.request("/api/profile");
  }

  apiKeys(): Promise<ApiKeyInfo[]> {
    return this.request("/api/keys");
  }

  createApiKey(name: string): Promise<CreatedApiKey> {
    return this.request("/api/keys", { method: "POST", body: JSON.stringify({ name }) });
  }

  revokeApiKey(id: number): Promise<void> {
    return this.request(`/api/keys/${id}`, { method: "DELETE" });
  }

  /** The owner's page, or null if they haven't made one. */
  async bioPage(): Promise<BioPage | null> {
    try {
      return await this.request<BioPage>("/api/bio");
    } catch (err) {
      if (err instanceof ApiError && err.status === 404) return null;
      throw err;
    }
  }

  /** Makes the page, or replaces it with this one. */
  saveBioPage(input: BioPageInput): Promise<BioPage> {
    return this.request("/api/bio", { method: "PUT", body: JSON.stringify(input) });
  }

  deleteBioPage(): Promise<void> {
    return this.request("/api/bio", { method: "DELETE" });
  }

  publicBio(handle: string): Promise<PublicBioPage> {
    return this.request(`/api/bio/${encodeURIComponent(handle)}`);
  }

  /** Deletes the account for good. `confirm` must be the word "delete"; the server ends the session. */
  deleteAccount(confirm: string): Promise<void> {
    return this.request("/api/profile", { method: "DELETE", body: JSON.stringify({ confirm }) });
  }

  logout(): Promise<void> {
    return this.request("/api/logout", { method: "POST" });
  }

  adminOverview(): Promise<AdminOverview> {
    return this.request("/api/admin/overview");
  }

  adminUsers(page = 1, q = "", pageSize = 20): Promise<Page<AdminUser>> {
    return this.request(`/api/admin/users?page=${page}&pageSize=${pageSize}&q=${encodeURIComponent(q)}`);
  }

  adminLinks(page = 1, q = "", owner: OwnerFilter = "", pageSize = 20): Promise<Page<AdminLink>> {
    return this.request(
      `/api/admin/links?page=${page}&pageSize=${pageSize}&q=${encodeURIComponent(q)}&owner=${encodeURIComponent(owner)}`,
    );
  }

  adminBlockedSites(): Promise<BlockedSites> {
    return this.request("/api/admin/blocked-sites");
  }

  /** Blocks a site. `site` is a name such as evil.example or any link to it. 400 errors come back per field (site, reason); 409 when it is already blocked. */
  blockSite(site: string, reason?: string): Promise<BlockedSite> {
    return this.request("/api/admin/blocked-sites", { method: "POST", body: JSON.stringify({ site, reason: reason || null }) });
  }

  unblockSite(id: number): Promise<void> {
    return this.request(`/api/admin/blocked-sites/${id}`, { method: "DELETE" });
  }

  adminReports(page = 1, pageSize = 20): Promise<Page<AdminReport>> {
    return this.request(`/api/admin/reports?page=${page}&pageSize=${pageSize}`);
  }

  /** Closes every open report of a link. */
  resolveReports(code: string, resolution: ReportResolution): Promise<void> {
    return this.request(`/api/admin/reports/${encodeURIComponent(code)}/resolve`, { method: "POST", body: JSON.stringify({ resolution }) });
  }

  /** Reports a link to the admin. Answers 202 with no body; 400 errors come back per field (link, reason, details). */
  reportLink(input: ReportLinkInput): Promise<void> {
    return this.request("/api/reports", { method: "POST", body: JSON.stringify(input) });
  }

  setBlocked(userId: number, blocked: boolean): Promise<void> {
    return this.request(`/api/admin/users/${userId}/${blocked ? "block" : "unblock"}`, { method: "POST" });
  }

  list(page = 1, pageSize = 20, { q = "", status = "all", sort = "newest", tag = "" }: LinkFilter = {}): Promise<Page<Link>> {
    const search = q.trim() ? `&q=${encodeURIComponent(q.trim())}` : "";
    const filter = status !== "all" ? `&status=${status}` : "";
    const order = sort !== "newest" ? `&sort=${sort}` : "";
    const tagged = tag ? `&tag=${encodeURIComponent(tag)}` : "";
    return this.request(`/api/links?page=${page}&pageSize=${pageSize}${search}${filter}${order}${tagged}`);
  }

  /** The caller's tags with how many of their links carry each, sorted by name. */
  tags(): Promise<TagCount[]> {
    return this.request("/api/tags");
  }

  create(input: CreateLinkInput): Promise<Link> {
    return this.request("/api/links", { method: "POST", body: JSON.stringify(input) });
  }

  /**
   * Shortens many URLs in one request. Nothing is created if any URL is invalid: the 400 lists each one under
   * errors["urls[i]"], where i is its position in `urls`.
   */
  async createMany(input: BulkCreateLinksInput): Promise<Link[]> {
    const res = await this.request<BulkCreateLinksResponse>("/api/links/bulk", { method: "POST", body: JSON.stringify(input) });
    return res.items;
  }

  update(code: string, input: UpdateLinkInput): Promise<Link> {
    return this.request(`/api/links/${encodeURIComponent(code)}`, { method: "PATCH", body: JSON.stringify(input) });
  }

  stats(code: string, days = 30): Promise<LinkStats> {
    return this.request(`/api/links/${encodeURIComponent(code)}/stats?days=${days}`);
  }

  remove(code: string): Promise<void> {
    return this.request(`/api/links/${encodeURIComponent(code)}`, { method: "DELETE" });
  }
}

/** Where the browser goes to sign in with a provider; it comes back to `returnTo` afterwards. */
export function loginUrl(provider: Provider, returnTo: string): string {
  return `/auth/login/${provider}?returnUrl=${encodeURIComponent(returnTo)}`;
}

/** The largest click limit the server accepts. Keep in step with LinkRules.MaxClickLimit. */
export const MAX_CLICK_LIMIT = 1_000_000;

/** The link has a click limit and every use has been made. */
export function isUsedUp(link: Link): boolean {
  return link.usesLeft === 0;
}

/** The link no longer works because its expiry has passed or its uses are all gone (the server treats both alike). */
export function isExpired(link: Link, now = new Date()): boolean {
  return (link.expiresAt !== null && new Date(link.expiresAt) <= now) || isUsedUp(link);
}
