import { render, screen, within } from "@testing-library/react";
import userEvent from "@testing-library/user-event";
import { App } from "@/App";
import { formatDay } from "@/format";
import { fakeApi, link } from "./support/fakeApi";

const ada = { name: "Ada Lovelace", email: "ada@example.com", provider: "google" as const, isAdmin: false };

/** The header's Sign in / Account button (the page can have other "Sign in" buttons). */
const headerButton = (name: string) => within(screen.getByRole("banner")).getByRole("button", { name });
const findHeaderButton = async (name: string) => within(await screen.findByRole("banner")).findByRole("button", { name });

/** Signs out from the account menu in the sidebar. */
async function signOutFromMenu(user: ReturnType<typeof userEvent.setup>) {
  await user.click(headerButton("Account"));
  await user.click(within(screen.getByRole("menu", { name: "Account" })).getByRole("menuitem", { name: "Sign out" }));
}

/** Renders the app and waits until it knows who is signed in. */
async function renderApp() {
  render(<App />);
  await within(screen.getByRole("banner")).findByRole("button", { name: /^(Sign in|Account)$/ });
  return userEvent.setup();
}

/** Signs in as the admin with the API key from the Sign in dialog. */
async function adminSignIn(key = "good-key", remember = false) {
  const user = await renderApp();
  await user.click(headerButton("Sign in"));
  await user.click(screen.getByRole("button", { name: "Admin? Use an API key" }));
  await user.type(screen.getByLabelText("API key"), key);
  if (remember) await user.click(screen.getByLabelText("Remember on this device"));
  await user.click(screen.getByRole("button", { name: "Continue" }));
  return user;
}

/** Opens the Links page from the main navigation. */
async function openLinks(user: ReturnType<typeof userEvent.setup>) {
  await user.click(screen.getByRole("link", { name: "My Links" }));
  return screen.findByRole("heading", { level: 1, name: "My Links" });
}

describe("App", () => {
  it("rejects a wrong API key", async () => {
    fakeApi();
    await adminSignIn("wrong-key");

    expect(await screen.findByRole("alert")).toHaveTextContent("That API key was rejected.");
    expect(screen.queryByRole("button", { name: "Account" })).not.toBeInTheDocument();
  });

  it("signs the admin in, lists links and keeps the key for this tab only by default", async () => {
    fakeApi({ links: [link({ code: "docs", clicks: 3 })] });
    const user = await adminSignIn();
    expect(await findHeaderButton("Account")).toBeInTheDocument();
    expect(screen.queryByRole("table")).not.toBeInTheDocument(); // the home page has no list
    await openLinks(user);

    expect(window.location.pathname).toBe("/links");
    const table = await screen.findByRole("table");
    expect(within(table).getByRole("link", { name: "/docs" })).toHaveAttribute("href", "https://ovi.test/docs");
    expect(within(table).getByText("3")).toBeInTheDocument();
    expect(sessionStorage.getItem("ovi.apiKey")).toBe("good-key");
    expect(localStorage.getItem("ovi.apiKey")).toBeNull();
  });

  it("remembers the key on this device when asked", async () => {
    fakeApi();
    const user = await adminSignIn("good-key", true);
    await findHeaderButton("Account");
    await openLinks(user);

    await screen.findByText(/No links yet/);
    expect(localStorage.getItem("ovi.apiKey")).toBe("good-key");
  });

  it("creates a link with a custom code when signed in, and finds it on the Links page", async () => {
    fakeApi({ user: ada });
    const user = await renderApp();
    expect(screen.getByText("Ada Lovelace")).toBeInTheDocument();

    await user.type(screen.getByLabelText("Long URL"), "https://example.com/new");
    await user.click(screen.getByRole("button", { name: /^Link options/ }));
    await user.type(screen.getByLabelText(/Custom code/), "fresh");
    await user.click(screen.getByRole("button", { name: "Shorten URL" }));

    const result = await screen.findByRole("region", { name: "New short link" });
    expect(within(result).getByRole("link", { name: "ovi.test/fresh" })).toBeInTheDocument();
    expect(within(result).getByRole("img")).toHaveAttribute("src", "https://ovi.test/fresh/qr");
    expect(screen.getByLabelText("Long URL")).toHaveValue("");

    await user.click(within(result).getByRole("link", { name: "All links" }));
    expect(await within(await screen.findByRole("table")).findByRole("link", { name: "/fresh" })).toBeInTheDocument();
  });

  it("shows the API's error when a code is taken", async () => {
    fakeApi({ links: [link({ code: "taken" })], user: ada });
    const user = await renderApp();

    await user.type(screen.getByLabelText("Long URL"), "https://example.com");
    await user.click(screen.getByRole("button", { name: /^Link options/ }));
    await user.type(screen.getByLabelText(/Custom code/), "taken");
    await user.click(screen.getByRole("button", { name: "Shorten URL" }));

    expect(await screen.findByRole("alert")).toHaveTextContent("Code 'taken' is already taken.");
  });

  it("protects a new link with a password when signed in, and marks it in the list", async () => {
    const { fetchMock, store } = fakeApi({ user: ada });
    const user = await renderApp();

    await user.type(screen.getByLabelText("Long URL"), "https://example.com/private");
    await user.click(screen.getByRole("button", { name: /^Link options/ }));
    const password = screen.getByLabelText(/^Password/);
    expect(password).toHaveAttribute("type", "password");
    await user.type(password, "open sesame");
    await user.click(screen.getByRole("button", { name: "Shorten URL" }));

    await screen.findByRole("region", { name: "New short link" });
    const post = fetchMock.mock.calls.find(([u, init]) => init?.method === "POST" && String(u) === "/api/links")!;
    expect(JSON.parse(String(post[1]!.body))).toMatchObject({ url: "https://example.com/private", password: "open sesame" });
    expect(store[0].hasPassword).toBe(true);
    expect(screen.getByLabelText(/^Password/)).toHaveValue("");

    await openLinks(user);
    const table = await screen.findByRole("table");
    expect(await within(table).findByText("(needs a password)")).toBeInTheDocument();
  });

  it("still sends a typed password after the options are folded away", async () => {
    const { fetchMock } = fakeApi({ user: ada });
    const user = await renderApp();

    await user.type(screen.getByLabelText("Long URL"), "https://example.com/private");
    const toggle = screen.getByRole("button", { name: /^Link options/ });
    await user.click(toggle);
    await user.type(screen.getByLabelText(/^Password/), "open sesame");
    await user.click(toggle);
    expect(screen.queryByLabelText(/^Password/)).not.toBeInTheDocument();
    await user.click(screen.getByRole("button", { name: "Shorten URL" }));

    await screen.findByRole("region", { name: "New short link" });
    const post = fetchMock.mock.calls.find(([u, init]) => init?.method === "POST" && String(u) === "/api/links")!;
    expect(JSON.parse(String(post[1]!.body))).toMatchObject({ password: "open sesame" });
  });

  it("sends every option after the panel is folded away, and says how many are set", async () => {
    const { fetchMock } = fakeApi({ user: ada });
    const user = await renderApp();

    await user.type(screen.getByLabelText("Long URL"), "https://example.com/sale");
    const toggle = screen.getByRole("button", { name: "Link options" });
    await user.click(toggle);
    await user.type(screen.getByLabelText(/Custom code/), "sale");
    await user.type(screen.getByLabelText(/Click limit/), "5");
    await user.click(toggle);
    expect(toggle).toHaveAccessibleName("Link options 2 set");
    await user.click(screen.getByRole("button", { name: "Shorten URL" }));

    await screen.findByRole("region", { name: "New short link" });
    const post = fetchMock.mock.calls.find(([u, init]) => init?.method === "POST" && String(u) === "/api/links")!;
    expect(JSON.parse(String(post[1]!.body))).toMatchObject({ customCode: "sale", maxClicks: 5 });
    expect(toggle).toHaveAccessibleName("Link options");
  });

  it("moves focus past the menu with Skip to content", async () => {
    fakeApi({ user: ada });
    const user = await renderApp();
    await user.tab();
    const skip = screen.getByRole("button", { name: "Skip to content" });
    expect(skip).toHaveFocus();
    await user.keyboard("{Enter}");
    expect(document.activeElement).toContainElement(screen.getByRole("main"));
  });

  it("doesn't let visitors set a password", async () => {
    const { fetchMock } = fakeApi();
    const user = await renderApp();

    await user.type(screen.getByLabelText("Long URL"), "https://example.com");
    await user.click(screen.getByRole("button", { name: /^Link options/ }));
    expect(screen.queryByLabelText(/^Password/)).not.toBeInTheDocument();
    expect(screen.getByText(/to choose your own code, limit clicks, set a password and add tags/)).toBeInTheDocument();
    await user.click(screen.getByRole("button", { name: "Shorten URL" }));

    await screen.findByRole("region", { name: "New short link" });
    const post = fetchMock.mock.calls.find(([u, init]) => init?.method === "POST" && String(u) === "/api/links")!;
    expect(JSON.parse(String(post[1]!.body))).not.toHaveProperty("password");
  });

  it("deletes a link after confirming", async () => {
    const { store } = fakeApi({ links: [link({ code: "gone" })], user: ada });
    const user = await renderApp();
    await openLinks(user);

    // Cancelling keeps the link.
    await user.click(await screen.findByRole("button", { name: "More actions for /gone" }));
    await user.click(screen.getByRole("menuitem", { name: "Delete /gone" }));
    await user.click(within(screen.getByRole("dialog", { name: "Delete /gone?" })).getByRole("button", { name: "Cancel" }));
    expect(screen.queryByRole("dialog")).not.toBeInTheDocument();
    expect(screen.getByRole("button", { name: "More actions for /gone" })).toHaveFocus();
    expect(store).toHaveLength(1);

    await user.click(screen.getByRole("button", { name: "More actions for /gone" }));
    await user.click(screen.getByRole("menuitem", { name: "Delete /gone" }));
    await user.click(within(screen.getByRole("dialog", { name: "Delete /gone?" })).getByRole("button", { name: "Delete link" }));

    await screen.findByText(/No links yet/);
    expect(store).toHaveLength(0);
    expect(screen.getByText("Deleted /gone")).toBeInTheDocument();
  });

  it("shows a link's stats and switches the date range", async () => {
    const { fetchMock } = fakeApi({ links: [link({ code: "docs" })], user: ada });
    const user = await renderApp();
    await openLinks(user);

    await user.click(await screen.findByRole("button", { name: "Stats for /docs" }));
    const dialog = await screen.findByRole("dialog", { name: "Stats for /docs" });
    expect(await within(dialog).findByText("Clicks, last 30 days")).toBeInTheDocument();
    expect(within(dialog).getByText("All-time clicks").nextSibling).toHaveTextContent("9");
    expect(within(dialog).getByText("Top referrer").nextSibling).toHaveTextContent("news.ycombinator.com");
    expect(within(dialog).getByRole("img", { name: /4 clicks between .* Busiest day .* with 3/ })).toBeInTheDocument();
    const devices = within(dialog).getByRole("region", { name: "Devices" });
    expect(within(devices).getByText("Desktop")).toBeInTheDocument();
    expect(within(devices).getByText(/75%/)).toBeInTheDocument();

    await user.click(within(dialog).getByRole("button", { name: "Last 7 days" }));
    expect(await within(dialog).findByText("Clicks, last 7 days")).toBeInTheDocument();
    expect(within(dialog).getByRole("button", { name: "Last 7 days" })).toHaveAttribute("aria-pressed", "true");
    expect(fetchMock).toHaveBeenCalledWith("/api/links/docs/stats?days=7", expect.anything());

    // The table view lists every day, so nothing depends on hovering the chart.
    await user.click(within(dialog).getByRole("button", { name: "Show table" }));
    expect(within(within(dialog).getByRole("table")).getAllByRole("row")).toHaveLength(8);

    await user.keyboard("{Escape}");
    expect(screen.queryByRole("dialog")).not.toBeInTheDocument();
    expect(screen.getByRole("button", { name: "Stats for /docs" })).toHaveFocus();
  });

  it("reads out a day's clicks from the keyboard", async () => {
    fakeApi({ links: [link({ code: "docs" })], user: ada });
    const user = await renderApp();
    await openLinks(user);

    await user.click(await screen.findByRole("button", { name: "Stats for /docs" }));
    const chart = await screen.findByRole("img", { name: /clicks between/ });
    chart.focus();
    await user.keyboard("{End}");
    // formatDay follows the system locale ("Nov 16" or "16 Nov"), so build the expected text with it.
    expect(screen.getByText(`on ${formatDay("2026-11-16", true)}`, { exact: false })).toHaveTextContent("3 clicks on");
    await user.keyboard("{ArrowLeft}");
    expect(screen.getByText(`on ${formatDay("2026-11-15", true)}`, { exact: false })).toHaveTextContent("1 click on");
  });

  it("marks expired links", async () => {
    fakeApi({ links: [link({ code: "old", expiresAt: "2020-01-01T00:00:00Z" })], user: ada });
    await openLinks(await renderApp());

    expect(await within(await screen.findByRole("table")).findByText("Expired")).toBeInTheDocument();
  });

  it("forgets a saved API key that stops working", async () => {
    sessionStorage.setItem("ovi.apiKey", "revoked-key");
    window.history.replaceState(null, "", "/links");
    fakeApi();
    await renderApp();

    expect(headerButton("Sign in")).toBeInTheDocument();
    expect(screen.queryByRole("table")).not.toBeInTheDocument();
    expect(screen.getByRole("heading", { name: "Sign in to see your links" })).toBeInTheDocument();
    expect(sessionStorage.getItem("ovi.apiKey")).toBeNull();
  });

  it("shortens without an account: random code, 30-day expiry, no custom code", async () => {
    const { fetchMock } = fakeApi();
    const user = await renderApp();

    await user.click(screen.getByRole("button", { name: /^Link options/ }));
    expect(screen.queryByLabelText(/Custom code/)).not.toBeInTheDocument();
    expect(screen.getByLabelText(/Expires/)).toBeEnabled();
    expect(screen.getByText(/Links last 30 days without an account/)).toBeInTheDocument();

    await user.type(screen.getByLabelText("Long URL"), "https://example.com/later");
    await user.click(screen.getByRole("button", { name: "Shorten URL" }));

    const result = await screen.findByRole("region", { name: "New short link" });
    expect(within(result).getByRole("link", { name: "ovi.test/anon123" })).toBeInTheDocument();
    expect(within(result).getByText(/^Expires /)).toBeInTheDocument();
    expect(within(result).queryByRole("link", { name: "All links" })).not.toBeInTheDocument();
    expect(screen.queryByRole("dialog")).not.toBeInTheDocument();
    const body = JSON.parse(String(fetchMock.mock.calls.find(([u]) => u === "/api/links")![1]!.body));
    expect(body.customCode).toBeUndefined();
  });

  it("offers Google and GitHub sign-in that comes back to the current page", async () => {
    window.history.replaceState(null, "", "/links");
    fakeApi();
    const user = await renderApp();

    await user.click(headerButton("Sign in"));
    const dialog = screen.getByRole("dialog", { name: "Sign in or sign up" });
    expect(within(dialog).getByRole("link", { name: "Continue with Google" })).toHaveAttribute(
      "href",
      "/auth/login/google?returnUrl=%2Flinks",
    );
    expect(within(dialog).getByRole("link", { name: "Continue with GitHub" })).toHaveAttribute(
      "href",
      "/auth/login/github?returnUrl=%2Flinks",
    );
  });

  it("only shows the providers the server has turned on", async () => {
    fakeApi({ providers: [] });
    const user = await renderApp();

    await user.click(headerButton("Sign in"));
    expect(screen.getByText("Sign-in isn't set up on this server yet.")).toBeInTheDocument();
    expect(screen.queryByRole("link", { name: /Continue with/ })).not.toBeInTheDocument();
  });

  it("signs a user out", async () => {
    const { state } = fakeApi({ user: ada });
    const user = await renderApp();

    await signOutFromMenu(user);
    expect(await findHeaderButton("Sign in")).toBeInTheDocument();
    expect(state.user).toBeNull();
    expect(screen.queryByText("Ada Lovelace")).not.toBeInTheDocument();
  });

  it("says so when a sign-in didn't finish", async () => {
    window.history.replaceState(null, "", "/?login=failed");
    fakeApi();
    const user = await renderApp();

    expect(screen.getByRole("alert")).toHaveTextContent("Sign-in didn't finish. Try again.");
    expect(window.location.search).toBe("");
    await user.click(screen.getByRole("button", { name: "Dismiss" }));
    expect(screen.queryByRole("alert")).not.toBeInTheDocument();
  });

  it("opens the Links page from a direct URL and lists the user's links", async () => {
    window.history.replaceState(null, "", "/links");
    fakeApi({ links: [link({ code: "deep" })], user: ada });
    await renderApp();

    expect(screen.getByRole("heading", { level: 1, name: "My Links" })).toBeInTheDocument();
    expect(screen.getByRole("link", { name: "My Links" })).toHaveAttribute("aria-current", "page");
    expect(screen.queryByLabelText("Long URL")).not.toBeInTheDocument();
    expect(await within(await screen.findByRole("table")).findByRole("link", { name: "/deep" })).toBeInTheDocument();
  });

  it("goes back to the home page with the browser's back button", async () => {
    fakeApi({ user: ada });
    const user = await renderApp();
    await openLinks(user);

    window.history.back();
    expect(await screen.findByLabelText("Long URL")).toBeInTheDocument();
    expect(window.location.pathname).toBe("/");

    await user.click(screen.getByRole("link", { name: "My Links" }));
    await user.click(screen.getByRole("link", { name: "New link" }));
    expect(await screen.findByLabelText("Long URL")).toBeInTheDocument();
    expect(window.location.pathname).toBe("/");
  });
});
