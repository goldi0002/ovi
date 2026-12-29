import { vi } from "vitest";
import { isExpired, type AdminReport, type BlockedSite, type AdminUser, type ApiKeyInfo, type BioPage, type BioPageInput, type Link, type LinkStats, type Profile, type Provider, type Session } from "@/api";

export function link(overrides: Partial<Link> = {}): Link {
  const code = overrides.code ?? "abc1234";
  return {
    code,
    shortUrl: `https://ovi.test/${code}`,
    qrCodeUrl: `https://ovi.test/${code}/qr`,
    url: "https://example.com/some/long/path",
    clicks: 0,
    createdAt: new Date(Date.now() - 60_000).toISOString(),
    lastClickedAt: null,
    expiresAt: null,
    maxClicks: null,
    usesLeft: null,
    hasPassword: false,
    tags: [],
    ...overrides,
  };
}

const json = (status: number, body: unknown) =>
  new Response(body === undefined ? null : JSON.stringify(body), {
    status,
    headers: { "Content-Type": status >= 400 ? "application/problem+json" : "application/json" },
  });

/** An in-memory fake of the Ovi API behind a mocked fetch. */
/** Stats for `code` over `days` days ending 2026-11-16, with clicks on the last two days. */
export function stats(code: string, days = 30, overrides: Partial<LinkStats> = {}): LinkStats {
  const daily = Array.from({ length: days }, (_, i) => {
    const date = new Date(Date.UTC(2026, 10, 16 - (days - 1 - i))).toISOString().slice(0, 10);
    return { date, clicks: i === days - 1 ? 3 : i === days - 2 ? 1 : 0 };
  });
  return {
    code,
    totalClicks: 9,
    days,
    clicksInRange: 4,
    daily,
    referrers: [
      { name: "news.ycombinator.com", clicks: 3 },
      { name: "Direct", clicks: 1 },
    ],
    devices: [
      { name: "Desktop", clicks: 3 },
      { name: "Mobile", clicks: 1 },
    ],
    browsers: [{ name: "Chrome", clicks: 4 }],
    ...overrides,
  };
}

interface FakeOptions {
  /** The admin API key the fake accepts. */
  apiKey?: string;
  links?: Link[];
  /** A signed-in user, as if the browser holds a session cookie (e.g. just back from Google). */
  user?: Session["user"];
  providers?: Provider[];
  /** Every provider that opens the signed-in account; by default only the one it signed in with. */
  signIns?: Provider[];
  /** Accounts listed in the admin dashboard. */
  users?: AdminUser[];
  /** Make POST /api/links/bulk answer 429, as when the create budget is used up. */
  bulkRateLimited?: boolean;
  /** Open reports the admin sees (grouped by link). */
  reports?: Omit<AdminReport, "siteBlocked">[];
  /** Sites already blocked from the dashboard, and the ones the Links__BlockedHosts setting blocks. */
  blockedSites?: BlockedSite[];
  configuredBlockedHosts?: string[];
  /** The signed-in user's personal API keys. */
  apiKeys?: ApiKeyInfo[];
  /** The signed-in user's link-in-bio page (a made one, or none). */
  bio?: BioPage | null;
}

export function adminUser(overrides: Partial<AdminUser> = {}): AdminUser {
  return {
    id: 1,
    name: "Ada Lovelace",
    email: "ada@example.com",
    emailVerified: true,
    provider: "google",
    isAdmin: false,
    blockedAt: null,
    createdAt: "2026-11-01T10:00:00Z",
    lastLoginAt: "2026-11-16T10:00:00Z",
    links: 2,
    clicks: 7,
    ...overrides,
  };
}

export function fakeApi({
  apiKey = "good-key",
  links = [],
  user = null,
  providers = ["google", "github"],
  signIns,
  users = [],
  bulkRateLimited = false,
  reports = [],
  blockedSites = [],
  configuredBlockedHosts = [],
  apiKeys = [],
  bio = null,
}: FakeOptions = {}) {
  const keys = [...apiKeys];
  const deletedAccounts: string[] = [];
  const bioState: { page: BioPage | null; nextEntryId: number } = { page: bio, nextEntryId: 500 };
  let nextKeyId = 100;
  const store = [...links];
  const accounts = [...users];
  const state = { user, bulkRateLimited };
  const openReports = [...reports];
  const blocked = [...blockedSites];
  let nextBlockedId = 900;
  const isSiteBlocked = (target: string) => {
    try {
      const host = new URL(target).hostname;
      return blocked.some((b) => host === b.host || host.endsWith(`.${b.host}`)) || configuredBlockedHosts.some((h) => host === h || host.endsWith(`.${h}`));
    } catch {
      return false;
    }
  };
  const submitted: { link: string; reason: string; details?: string }[] = [];
  let bulkCount = 0;
  const fetchMock = vi.fn(async (input: RequestInfo | URL, init: RequestInit = {}) => {
    const url = new URL(String(input), "http://localhost");
    const headers = new Headers(init.headers);
    const key = headers.get("X-Api-Key");
    if (key !== null && key !== apiKey) return json(401, { title: "Missing or invalid API key." });
    const admin = key !== null || state.user?.isAdmin === true;
    const signedIn = admin || state.user !== null;

    const method = init.method ?? "GET";
    if (url.pathname === "/api/session")
      return json(200, { user: state.user, admin, providers, anonymousLinkDays: 30 } satisfies Session);
    if (url.pathname === "/api/bio" && method === "GET") {
      if (!state.user) return json(401, { title: "Sign in to make a link-in-bio page." });
      return bioState.page ? json(200, bioState.page) : json(404, { title: "Not Found" });
    }
    if (url.pathname === "/api/bio" && method === "PUT") {
      if (!state.user) return json(401, { title: "Sign in to make a link-in-bio page." });
      const input = JSON.parse(String(init.body)) as BioPageInput;
      if (input.handle === "taken") return json(409, { title: 'The handle "taken" is taken. Choose another.' });
      const errors: Record<string, string[]> = {};
      if (input.handle.length < 3) errors.handle = ["The handle must be 3 to 32 letters, digits, - or _."];
      if (!input.title) errors.title = ["Give the page a title of 1 to 60 characters."];
      input.entries.forEach((e, i) => {
        if (!/^https?:\/\//.test(e.url)) errors[`entries[${i}].url`] = ["Enter a full web address starting with http:// or https://."];
      });
      if (Object.keys(errors).length > 0) return json(400, { errors });
      const before = bioState.page?.entries ?? [];
      bioState.page = {
        handle: input.handle.toLowerCase(),
        pageUrl: `http://localhost/b/${input.handle.toLowerCase()}`,
        title: input.title,
        description: input.description || null,
        updatedAt: "2026-11-30T12:00:00Z",
        entries: input.entries.map((e) => ({
          id: e.id ?? bioState.nextEntryId++,
          label: e.label,
          url: e.url,
          clicks: before.find((b) => b.id === e.id && b.url === e.url)?.clicks ?? 0,
        })),
      };
      return json(200, bioState.page);
    }
    if (url.pathname === "/api/bio" && method === "DELETE") {
      if (!bioState.page) return json(404, { title: "Not Found" });
      bioState.page = null;
      return json(204, undefined);
    }
    const publicBio = /^\/api\/bio\/([^/]+)$/.exec(url.pathname);
    if (publicBio && method === "GET") {
      const page = bioState.page;
      if (!page || page.handle !== decodeURIComponent(publicBio[1]!).toLowerCase()) return json(404, { title: "Not Found" });
      return json(200, {
        handle: page.handle,
        title: page.title,
        description: page.description,
        entries: page.entries.map((e) => ({ id: e.id, label: e.label, host: new URL(e.url).host })),
      });
    }
    if (url.pathname === "/api/keys" && method === "GET") return state.user ? json(200, keys) : json(401, { title: "Sign in to manage API keys." });
    if (url.pathname === "/api/keys" && method === "POST") {
      if (!state.user) return json(401, { title: "Sign in to manage API keys." });
      const { name } = JSON.parse(String(init.body)) as { name: string };
      if (keys.length >= 5) return json(409, { title: "You can have up to 5 API keys. Revoke one first." });
      if (!name.trim()) return json(400, { errors: { name: ["Give the key a name of 1 to 64 characters."] } });
      const info: ApiKeyInfo = { id: nextKeyId++, name: name.trim(), prefix: "ovi_Ab12", createdAt: "2026-11-30T12:00:00Z", lastUsedAt: null };
      keys.unshift(info);
      return json(201, { info, key: `ovi_Ab12${"x".repeat(28)}` });
    }
    const keyMatch = /^\/api\/keys\/(\d+)$/.exec(url.pathname);
    if (keyMatch && method === "DELETE") {
      const at = keys.findIndex((k) => k.id === Number(keyMatch[1]));
      if (at < 0) return json(404, { title: "Not Found" });
      keys.splice(at, 1);
      return json(204, undefined);
    }
    if (method === "GET" && url.pathname === "/api/profile") {
      if (!state.user) return json(signedIn ? 404 : 401, { title: signedIn ? "The API key has no profile." : "Sign in to see your profile." });
      const mine = store;
      return json(200, {
        ...state.user,
        signIns: signIns ?? [state.user.provider],
        createdAt: "2026-10-01T10:00:00Z",
        lastLoginAt: "2026-11-16T10:00:00Z",
        links: mine.length,
        activeLinks: mine.filter((l) => !isExpired(l)).length,
        totalClicks: mine.reduce((sum, l) => sum + l.clicks, 0),
      } satisfies Profile);
    }
    if (method === "DELETE" && url.pathname === "/api/profile") {
      if (!state.user) return json(401, { title: "Sign in to manage your account." });
      const { confirm } = JSON.parse(String(init.body ?? "{}")) as { confirm?: string };
      if (confirm?.trim().toLowerCase() !== "delete") return json(400, { errors: { confirm: ['Type "delete" to confirm.'] } });
      deletedAccounts.push(state.user.name);
      state.user = null;
      return json(204, undefined);
    }
    if (method === "POST" && url.pathname === "/api/logout") {
      state.user = null;
      return json(204, undefined);
    }
    if (method === "POST" && url.pathname === "/api/links" && !signedIn) {
      const body = JSON.parse(String(init.body)) as { url: string; customCode?: string };
      if (body.customCode) return json(400, { errors: { customCode: ["Sign in to choose a custom code."] } });
      const created = link({ code: "anon123", url: body.url, expiresAt: "2026-12-17T12:00:00Z" });
      store.unshift(created);
      return json(201, created);
    }
    if (method === "POST" && url.pathname === "/api/reports") {
      const body = JSON.parse(String(init.body)) as { link: string; reason: string; details?: string };
      if (!/^[\w-]{3,32}$/.test(body.link.replace(/^https?:\/\/[^/]+\//, "")))
        return json(400, { errors: { link: ["Enter an Ovi short link or its code."] } });
      if (body.link.endsWith("nope")) return json(404, { title: "We couldn't find that Ovi link." });
      submitted.push(body);
      return json(202, undefined);
    }
    if (method === "POST" && url.pathname === "/api/links/bulk") {
      if (!signedIn) return json(401, { title: "Sign in to shorten many links at once." });
      if (state.bulkRateLimited) return json(429, { title: "You've made too many links in the last minute; try again shortly." });
      const body = JSON.parse(String(init.body)) as {
        urls?: string[];
        expiresAt?: string;
        items?: { url: string; customCode?: string; expiresAt?: string }[];
      };
      if (body.items) {
        const errors: Record<string, string[]> = {};
        body.items.forEach((it, i) => {
          if (it.customCode === "taken") errors[`items[${i}].customCode`] = ["Code 'taken' is already taken."];
        });
        if (Object.keys(errors).length > 0) return json(400, { title: "One or more validation errors occurred.", errors });
        const made = body.items.map((it) =>
          link({ code: it.customCode ?? `bulk${++bulkCount}`, url: it.url, expiresAt: it.expiresAt ?? body.expiresAt ?? null }),
        );
        store.unshift(...[...made].reverse());
        return json(201, { items: made });
      }
      const urls = body.urls ?? [];
      if (urls.length === 0) return json(400, { title: "One or more validation errors occurred.", errors: { urls: ["Add at least one URL."] } });
      if (urls.length > 25)
        return json(400, { title: "One or more validation errors occurred.", errors: { urls: ["You can shorten at most 25 URLs at once."] } });
      const errors: Record<string, string[]> = {};
      urls.forEach((u, i) => {
        if (!/^https?:\/\/\S+$/.test(u)) errors[`urls[${i}]`] = ["Enter a full web address starting with http:// or https://."];
      });
      if (body.expiresAt !== undefined && new Date(body.expiresAt) <= new Date())
        errors.expiresAt = ["The expiry date must be in the future."];
      if (Object.keys(errors).length > 0) return json(400, { title: "One or more validation errors occurred.", errors });
      const items = urls.map((u) => link({ code: `bulk${++bulkCount}`, url: u, expiresAt: body.expiresAt ?? null }));
      store.unshift(...[...items].reverse());
      return json(201, { items });
    }
    if (!signedIn) return json(401, { title: "Sign in to see and manage your links." });

    if (url.pathname.startsWith("/api/admin/")) {
      if (!admin) return json(403, { title: "Admins only." });
      const q = (url.searchParams.get("q") ?? "").toLowerCase();
      const page = (items: unknown[]) => json(200, { items, page: 1, pageSize: 20, total: items.length });
      if (url.pathname === "/api/admin/overview")
        return json(200, {
          users: accounts.length,
          blockedUsers: accounts.filter((a) => a.blockedAt).length,
          links: store.length,
          anonymousLinks: 1,
          expiredLinks: 0,
          deletedLinks: 3,
          totalClicks: 42,
          openReports: openReports.reduce((n, r) => n + r.openReports, 0),
          dailyClicks: stats("x", 14).daily.map((d) => ({ date: d.date, count: d.clicks })),
          dailySignups: stats("x", 14).daily.map((d) => ({ date: d.date, count: 0 })),
          topLinks: store.slice(0, 5).map((l) => ({ code: l.code, shortUrl: l.shortUrl, url: l.url, clicks: l.clicks, ownerName: "Ada Lovelace" })),
        });
      if (url.pathname === "/api/admin/users")
        return page(accounts.filter((a) => !q || a.name.toLowerCase().includes(q) || a.email?.toLowerCase().includes(q)));
      if (url.pathname === "/api/admin/links") {
        const owner = url.searchParams.get("owner") ?? "";
        const rows = store
          .filter((l) => !q || l.code.toLowerCase().includes(q) || l.url.toLowerCase().includes(q))
          .map((l, i) => ({ link: l, owner: i === 0 ? { id: 1, name: "Ada Lovelace", email: "ada@example.com" } : null, anonymous: i !== 0, siteBlocked: isSiteBlocked(l.url) }))
          .filter((r) => !owner || (owner === "anonymous" ? r.anonymous : owner === "apikey" ? false : r.owner?.id === Number(owner)));
        return page(rows);
      }
      if (url.pathname === "/api/admin/reports") return page(openReports.map((r) => ({ ...r, siteBlocked: isSiteBlocked(r.url) })));
      if (url.pathname === "/api/admin/blocked-sites") {
        if (method === "GET") return json(200, { items: blocked, configuredHosts: configuredBlockedHosts });
        const body = JSON.parse(String(init.body ?? "{}")) as { site?: string; reason?: string | null };
        const typed = (body.site ?? "").trim().toLowerCase();
        let host = "";
        try {
          host = new URL(typed.includes("://") ? typed : `https://${typed}`).hostname;
        } catch {
          // Not a name: answered below.
        }
        if (!host.includes(".")) return json(400, { errors: { site: ["That isn't a site name. Use a name such as evil.example (letters, digits, dots and hyphens)."] } });
        if (blocked.some((b) => host === b.host || host.endsWith(`.${b.host}`)) || configuredBlockedHosts.includes(host))
          return json(409, { title: "That site is already blocked." });
        const made: BlockedSite = { id: nextBlockedId++, host, reason: body.reason ?? null, createdAt: "2026-12-03T12:00:00Z", blockedBy: "Grace Hopper" };
        blocked.unshift(made);
        return json(201, made);
      }
      const unblock = url.pathname.match(/^\/api\/admin\/blocked-sites\/(\d+)$/);
      if (method === "DELETE" && unblock) {
        const at = blocked.findIndex((b) => b.id === Number(unblock[1]));
        if (at < 0) return json(404, { title: "Not Found" });
        blocked.splice(at, 1);
        return json(204, undefined);
      }
      const resolve = url.pathname.match(/^\/api\/admin\/reports\/([^/]+)\/resolve$/);
      if (method === "POST" && resolve) {
        const at = openReports.findIndex((r) => r.code === resolve[1]);
        if (at < 0) return json(404, { title: "Not Found" });
        openReports.splice(at, 1);
        return json(204, undefined);
      }
      const block = url.pathname.match(/^\/api\/admin\/users\/(\d+)\/(block|unblock)$/);
      if (method === "POST" && block) {
        const account = accounts.find((a) => a.id === Number(block[1]));
        if (!account) return json(404, { title: "Not Found" });
        account.blockedAt = block[2] === "block" ? "2026-11-17T12:00:00Z" : null;
        return json(204, undefined);
      }
    }

    if (method === "GET" && url.pathname === "/api/links") {
      const page = Number(url.searchParams.get("page") ?? 1);
      const size = Number(url.searchParams.get("pageSize") ?? 50);
      const q = (url.searchParams.get("q") ?? "").toLowerCase();
      const status = url.searchParams.get("status") ?? "all";
      const tag = (url.searchParams.get("tag") ?? "").trim().toLowerCase();
      const expired = (l: Link) => isExpired(l);
      const matches = store
        .filter((l) => !q || l.code.toLowerCase().includes(q) || l.url.toLowerCase().includes(q))
        .filter((l) => !tag || l.tags.includes(tag))
        .filter((l) => status === "all" || (status === "expired") === expired(l));
      // Same orders as the API: "expiring" is will-expire (soonest first), then never, then already expired.
      const sort = url.searchParams.get("sort") ?? "newest";
      const expiryGroup = (l: Link) => (expired(l) ? 2 : l.expiresAt === null ? 1 : 0);
      if (sort === "clicks") matches.sort((a, b) => b.clicks - a.clicks);
      else if (sort === "expiring")
        matches.sort(
          (a, b) => expiryGroup(a) - expiryGroup(b) || new Date(a.expiresAt ?? 0).getTime() - new Date(b.expiresAt ?? 0).getTime(),
        );
      return json(200, { items: matches.slice((page - 1) * size, page * size), page, pageSize: size, total: matches.length });
    }
    if (method === "GET" && url.pathname === "/api/tags") {
      const counts = new Map<string, number>();
      for (const l of store) for (const t of l.tags) counts.set(t, (counts.get(t) ?? 0) + 1);
      return json(200, [...counts].sort(([a], [b]) => (a < b ? -1 : 1)).map(([name, links]) => ({ name, links })));
    }
    const patch = url.pathname.match(/^\/api\/links\/([^/]+)$/);
    if (method === "PATCH" && patch) {
      const existing = store.find((l) => l.code === decodeURIComponent(patch[1]));
      if (!existing) return json(404, { title: "Not Found" });
      const body = JSON.parse(String(init.body)) as {
        url?: string;
        expiresAt?: string;
        clearExpiry?: boolean;
        maxClicks?: number;
        clearMaxClicks?: boolean;
        password?: string;
        clearPassword?: boolean;
        tags?: string[];
      };
      const errors: Record<string, string[]> = {};
      if (body.url !== undefined && !/^https?:\/\/\S+$/.test(body.url))
        errors.url = ["Enter a full web address starting with http:// or https://."];
      if (body.expiresAt !== undefined && new Date(body.expiresAt) <= new Date())
        errors.expiresAt = ["The expiry date must be in the future."];
      if (body.maxClicks !== undefined && (body.maxClicks < 1 || body.maxClicks > 1_000_000))
        errors.maxClicks = ["The click limit must be a whole number from 1 to 1,000,000."];
      if (body.password !== undefined && (body.password.length < 6 || body.password.length > 128))
        errors.password = ["The password must be 6 to 128 characters."];
      if (Object.keys(errors).length > 0) return json(400, { title: "One or more validation errors occurred.", errors });
      if (body.url !== undefined) existing.url = body.url;
      if (body.clearMaxClicks) Object.assign(existing, { maxClicks: null, usesLeft: null });
      else if (body.maxClicks !== undefined) {
        const used = existing.maxClicks === null ? 0 : existing.maxClicks - (existing.usesLeft ?? 0);
        Object.assign(existing, { maxClicks: body.maxClicks, usesLeft: Math.max(0, body.maxClicks - used) });
      }
      if (body.clearExpiry) existing.expiresAt = null;
      else if (body.expiresAt !== undefined) existing.expiresAt = body.expiresAt;
      if (body.tags !== undefined) existing.tags = [...body.tags];
      if (body.clearPassword) existing.hasPassword = false;
      else if (body.password !== undefined) existing.hasPassword = true;
      return json(200, existing);
    }
    if (method === "POST" && url.pathname === "/api/links") {
      const body = JSON.parse(String(init.body)) as {
        url: string;
        customCode?: string;
        expiresAt?: string;
        maxClicks?: number;
        password?: string;
        tags?: string[];
      };
      if (!/^https?:\/\//.test(body.url))
        return json(400, { title: "Validation failed", errors: { url: ["Url must be an absolute http or https URL."] } });
      if (body.customCode && store.some((l) => l.code === body.customCode))
        return json(409, { title: `Code '${body.customCode}' is already taken.` });
      if (body.password !== undefined && (body.password.length < 6 || body.password.length > 128))
        return json(400, { title: "Validation failed", errors: { password: ["The password must be 6 to 128 characters."] } });
      const created = link({
        code: body.customCode ?? "gen1234",
        url: body.url,
        expiresAt: body.expiresAt ?? null,
        maxClicks: body.maxClicks ?? null,
        usesLeft: body.maxClicks ?? null,
        hasPassword: body.password !== undefined,
        tags: body.tags ?? [],
      });
      store.unshift(created);
      return json(201, created);
    }
    const st = url.pathname.match(/^\/api\/links\/(.+)\/stats$/);
    if (method === "GET" && st) {
      const code = decodeURIComponent(st[1]);
      if (!store.some((l) => l.code === code)) return json(404, { title: "Not Found" });
      return json(200, stats(code, Number(url.searchParams.get("days") ?? 30)));
    }
    const del = url.pathname.match(/^\/api\/links\/(.+)$/);
    if (method === "DELETE" && del) {
      const i = store.findIndex((l) => l.code === decodeURIComponent(del[1]));
      if (i < 0) return json(404, { title: "Not Found" });
      store.splice(i, 1);
      return json(204, undefined);
    }
    return json(404, { title: "Not Found" });
  });
  vi.stubGlobal("fetch", fetchMock);
  return { fetchMock, store, state, accounts, submitted, openReports, blocked, keys, deletedAccounts, bioState };
}
