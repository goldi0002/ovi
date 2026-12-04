import assert from "node:assert/strict";
import { test } from "node:test";
import { checkKey, errorText, expiryValue, isShortenable, originPattern, parseServer, shorten } from "../lib.js";

test("parseServer accepts https and local http only, as just an origin", () => {
  assert.equal(parseServer("https://getovi.link"), "https://getovi.link");
  assert.equal(parseServer("  https://getovi.link/ "), "https://getovi.link");
  assert.equal(parseServer("http://localhost:5080"), "http://localhost:5080");
  assert.equal(parseServer("http://127.0.0.1:5080/"), "http://127.0.0.1:5080");
  assert.equal(parseServer("getovi.link"), "https://getovi.link");
  assert.equal(parseServer("self.example.org:8443"), "https://self.example.org:8443");
  for (const bad of ["http://example.com", "ftp://example.com", "", null, "not a url", "javascript:alert(1)", "https://",
    "https://example.com/path", "https://example.com/?a=1", "https://example.com/#x", "https://user:pw@example.com"])
    assert.ok(parseServer(bad) instanceof Error, `should reject ${bad}`);
});

test("originPattern", () => assert.equal(originPattern("https://x.test:8443"), "https://x.test:8443/*"));

test("isShortenable allows web pages only", () => {
  assert.ok(isShortenable("https://example.com/a?b=1"));
  assert.ok(isShortenable("http://example.com"));
  for (const bad of ["chrome://extensions", "about:blank", "file:///etc/passwd", "moz-extension://x/y", "", undefined, "not a url"])
    assert.ok(!isShortenable(bad), `should refuse ${bad}`);
});

test("expiryValue", () => {
  const now = new Date("2026-12-03T10:00:00Z");
  assert.equal(expiryValue(null, now), null);
  assert.equal(expiryValue(7, now), "2026-12-10T10:00:00.000Z");
});

test("errorText uses the server's reasons, then the status", () => {
  assert.equal(errorText(400, { errors: { url: ["That URL isn't allowed."] } }), "That URL isn't allowed.");
  assert.equal(errorText(400, { errors: { customCode: ["Taken."] } }), "customCode: Taken.");
  assert.equal(errorText(409, { title: "Nope" }), "Nope");
  assert.equal(errorText(500, null), "The server answered 500.");
  assert.equal(errorText(401, null), "The server answered 401. Check your API key in Settings.");
  assert.equal(errorText(429, { title: "Slow down" }, 12), "Slow down Try again in 12 s.");
});

const settings = { server: "https://getovi.link", key: "ovi_secret" };
const reply = (status, body, headers = {}) => ({ ok: status >= 200 && status < 300, status, json: async () => body, headers: new Headers(headers) });

test("shorten sends the key only as a header, with no cookies and no redirects", async () => {
  let seen;
  const fetchFn = async (url, init) => { seen = { url, init }; return reply(201, { code: "abc", shortUrl: "https://getovi.link/abc" }); };
  const result = await shorten(fetchFn, settings, "https://example.com/long", { customCode: "abc", days: 7 }, new Date("2026-12-03T10:00:00Z"));
  assert.deepEqual(result, { shortUrl: "https://getovi.link/abc", code: "abc" });
  assert.equal(seen.url, "https://getovi.link/api/links");
  assert.equal(seen.init.method, "POST");
  assert.equal(seen.init.headers["X-Api-Key"], "ovi_secret");
  assert.equal(seen.init.credentials, "omit");
  assert.equal(seen.init.redirect, "error");
  assert.deepEqual(JSON.parse(seen.init.body), { url: "https://example.com/long", customCode: "abc", expiresAt: "2026-12-10T10:00:00.000Z" });
  assert.ok(!seen.url.includes("ovi_secret") && !seen.init.body.includes("ovi_secret"));
});

test("shorten leaves out an empty code and no expiry", async () => {
  let body;
  await shorten(async (_u, init) => { body = JSON.parse(init.body); return reply(201, { code: "a", shortUrl: "https://getovi.link/a" }); }, settings, "https://e.com");
  assert.deepEqual(body, { url: "https://e.com" });
});

test("shorten turns refusals and failures into readable errors", async () => {
  await assert.rejects(shorten(async () => reply(400, { errors: { url: ["Bad."] } }), settings, "x"), { message: "Bad." });
  await assert.rejects(shorten(async () => reply(401, null), settings, "x"), /Check your API key/);
  await assert.rejects(shorten(async () => reply(429, { title: "Slow" }, { "Retry-After": "30" }), settings, "x"), { message: "Slow Try again in 30 s." });
  await assert.rejects(shorten(async () => { throw new TypeError("boom: ovi_secret"); }, settings, "x"),
    (e) => e.message === "Can't reach getovi.link. Check the address and your connection." && !e.message.includes("ovi_secret"));
  await assert.rejects(shorten(async () => reply(200, { hello: 1 }), settings, "x"), /isn't what Ovi sends|wasn't what Ovi sends/);
});

test("checkKey accepts an Ovi server that takes the key, asking safely", async () => {
  let seen;
  await checkKey(async (url, init) => { seen = { url, init }; return reply(200, { items: [], page: 1, pageSize: 1, total: 0 }); }, settings);
  assert.equal(seen.url, "https://getovi.link/api/links?pageSize=1");
  assert.equal(seen.init.headers["X-Api-Key"], "ovi_secret");
  assert.equal(seen.init.credentials, "omit");
  assert.equal(seen.init.redirect, "error");
  assert.ok(!seen.url.includes("ovi_secret"));
});

test("checkKey refuses a server that answers 200 but isn't Ovi", async () => {
  for (const body of [null, { hello: 1 }, { items: [] }, { items: "x", total: 0 }, []])
    await assert.rejects(checkKey(async () => reply(200, body), settings), { message: "getovi.link didn't answer like an Ovi server. Check the address." });
  // An HTML page: json() throws.
  await assert.rejects(checkKey(async () => ({ ok: true, status: 200, json: async () => { throw new SyntaxError("<"); }, headers: new Headers() }), settings),
    /didn't answer like an Ovi server/);
});

test("checkKey explains refusals, including how long to wait", async () => {
  await assert.rejects(checkKey(async () => reply(401, { title: "Unauthorized" }), settings), { message: "getovi.link rejected that key." });
  await assert.rejects(checkKey(async () => reply(429, { title: "Too many requests" }, { "Retry-After": "20" }), settings),
    { message: "Too many requests Try again in 20 s." });
  await assert.rejects(checkKey(async () => reply(429, null), settings), { message: "The server answered 429." });
  await assert.rejects(checkKey(async () => reply(500, null), settings), { message: "The server answered 500." });
  await assert.rejects(checkKey(async () => { throw new TypeError("ovi_secret"); }, settings), { message: "Can't reach getovi.link. Check the address." });
});
