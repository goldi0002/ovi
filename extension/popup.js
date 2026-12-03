import { DEFAULT_SERVER, EXPIRIES, errorText, isShortenable, originPattern, parseServer, shorten } from "./lib.js";

// Chrome and Firefox both offer promises here: `browser` in Firefox, `chrome` in Chrome.
const api = globalThis.browser ?? globalThis.chrome;
const $ = (id) => document.getElementById(id);

let settings = { server: DEFAULT_SERVER, key: "" };
let tabUrl = "";

function say(el, text, kind = "") {
  el.textContent = text;
  if (kind) el.dataset.kind = kind;
  else delete el.dataset.kind;
}

async function load() {
  const stored = await api.storage.local.get(["server", "key"]);
  settings = { server: stored.server || DEFAULT_SERVER, key: stored.key || "" };
}

function show(view) {
  $("main").hidden = view !== "main";
  $("settings").hidden = view !== "settings";
  $("open-settings").hidden = view === "settings" && !settings.key;
  if (view === "settings") {
    $("server").value = settings.server;
    $("key").value = "";
    $("key").placeholder = settings.key ? "Saved. Paste a new key to replace it." : "ovi_…";
    $("profile-link").href = `${settings.server}/profile`;
    $("signout").hidden = !settings.key;
  }
}

async function showMain() {
  const [tab] = await api.tabs.query({ active: true, currentWindow: true });
  tabUrl = tab?.url ?? "";
  if (isShortenable(tabUrl)) {
    const url = new URL(tabUrl);
    $("page-host").textContent = url.host;
    $("page-url").textContent = tabUrl;
  } else {
    $("page-host").textContent = "This page can't be shortened";
    $("page-url").textContent = "Only web pages (http and https) can be.";
    $("shorten").disabled = true;
  }
  show("main");
}

async function copy(text) {
  try {
    await navigator.clipboard.writeText(text);
    return true;
  } catch {
    return false;
  }
}

/** Asks for permission to call the server, once; the browser remembers the answer. Needs a click to be allowed. */
async function allowServer(server) {
  try {
    return await api.permissions.request({ origins: [originPattern(server)] });
  } catch {
    return false;
  }
}

$("shorten").addEventListener("click", async () => {
  const button = $("shorten");
  const status = $("status");
  button.disabled = true;
  say(status, "Shortening…");
  $("result").hidden = true;
  try {
    if (!(await allowServer(settings.server))) throw new Error(`Allow access to ${new URL(settings.server).host} to shorten links.`);
    const days = $("expiry").value === "" ? null : Number($("expiry").value);
    const { shortUrl } = await shorten(fetch, settings, tabUrl, { customCode: $("code").value.trim() || undefined, days });
    $("short").value = shortUrl;
    $("result").hidden = false;
    say(status, (await copy(shortUrl)) ? "Copied to the clipboard." : "Press Copy to copy it.", "ok");
    $("short").select();
  } catch (error) {
    say(status, error.message, "error");
  } finally {
    button.disabled = false;
  }
});

$("copy").addEventListener("click", async () => {
  say($("status"), (await copy($("short").value)) ? "Copied to the clipboard." : "Couldn't copy. Select the link and copy it.", "ok");
});

$("open-settings").addEventListener("click", () => {
  say($("settings-status"), "");
  show("settings");
});

$("signout").addEventListener("click", async () => {
  await api.storage.local.remove("key");
  settings.key = "";
  say($("settings-status"), "The key was removed from this browser.", "ok");
  show("settings");
});

$("settings").addEventListener("submit", async (event) => {
  event.preventDefault();
  const status = $("settings-status");
  const server = parseServer($("server").value);
  if (server instanceof Error) return say(status, server.message, "error");
  const key = $("key").value.trim() || (server === settings.server ? settings.key : "");
  if (!key) return say(status, "Paste your API key.", "error");

  $("save").disabled = true;
  say(status, "Checking the key…");
  try {
    if (!(await allowServer(server))) return say(status, `Allow access to ${new URL(server).host} so the key can be checked.`, "error");
    // Check it before saving, so a typo isn't kept.
    let response;
    try {
      response = await fetch(`${server}/api/links?pageSize=1`, {
        headers: { "X-Api-Key": key, Accept: "application/json" },
        credentials: "omit", redirect: "error", cache: "no-store", referrerPolicy: "no-referrer",
      });
    } catch {
      return say(status, `Can't reach ${new URL(server).host}. Check the address.`, "error");
    }
    if (!response.ok) {
      const body = await response.json().catch(() => null);
      return say(status, response.status === 401 ? `${new URL(server).host} rejected that key.` : errorText(response.status, body), "error");
    }
    await api.storage.local.set({ server, key });
    settings = { server, key };
    await showMain();
  } finally {
    $("save").disabled = false;
  }
});

for (const { label, days } of EXPIRIES) {
  const option = document.createElement("option");
  option.value = days ?? "";
  option.textContent = label;
  $("expiry").append(option);
}

await load();
if (settings.key) await showMain();
else show("settings");
