import { render, screen, waitFor, within } from "@testing-library/react";
import userEvent from "@testing-library/user-event";
import { App } from "@/App";
import { adminUser, fakeApi, link } from "../support/fakeApi";

const boss = { name: "Grace Hopper", email: "boss@example.com", provider: "google" as const, isAdmin: true };
const ada = { name: "Ada Lovelace", email: "ada@example.com", provider: "google" as const, isAdmin: false };

async function openAdmin() {
  window.history.replaceState(null, "", "/admin");
  render(<App />);
  await within(screen.getByRole("banner")).findByRole("button", { name: /^(Sign in|Account)$/ });
  return userEvent.setup();
}

describe("Admin page", () => {
  it("shows the Admin item only to admins", async () => {
    fakeApi({ user: ada });
    render(<App />);
    await within(screen.getByRole("banner")).findByRole("button", { name: "Account" });
    expect(screen.queryByRole("link", { name: "Admin" })).not.toBeInTheDocument();
  });

  it("turns away signed-in users who aren't admins, without calling the admin API", async () => {
    const { fetchMock } = fakeApi({ user: ada });
    await openAdmin();

    expect(screen.getByRole("heading", { name: "Admins only" })).toBeInTheDocument();
    expect(screen.getByText("Your account doesn't have admin access.")).toBeInTheDocument();
    expect(fetchMock.mock.calls.some(([u]) => String(u).startsWith("/api/admin"))).toBe(false);
  });

  it("asks visitors to sign in", async () => {
    fakeApi();
    await openAdmin();
    expect(screen.getByText("Sign in with an admin account to see this page.")).toBeInTheDocument();
  });

  it("shows totals, users and links to an admin", async () => {
    fakeApi({ user: boss, users: [adminUser(), adminUser({ id: 2, name: "Grace Hopper", isAdmin: true })], links: [link({ code: "adas" }), link({ code: "anon1" })] });
    const user = await openAdmin();

    expect(within(screen.getByRole("banner")).getByRole("link", { name: "Admin" })).toHaveAttribute("aria-current", "page");
    const overview = await screen.findByRole("region", { name: "Overview" });
    expect(within(overview).getByText("Total clicks").nextSibling).toHaveTextContent("42");
    expect(within(overview).getByRole("img", { name: /clicks between/ })).toBeInTheDocument();

    const users = await screen.findByRole("list", { name: "Users" });
    expect(within(users).getByText("Ada Lovelace")).toBeInTheDocument();
    expect(within(users).getByText("Admin")).toBeInTheDocument();
    // Admins can't be suspended, so only Ada has the button.
    expect(within(users).getAllByRole("button", { name: /^Suspend/ })).toHaveLength(1);

    await user.click(screen.getByRole("tab", { name: "Links" }));
    const links = await screen.findByRole("list", { name: "All links" });
    expect(within(links).getByRole("link", { name: "/adas" })).toBeInTheDocument();
    expect(within(links).getByText(/^Ada Lovelace \(ada@example.com\)/)).toBeInTheDocument();
  });

  it("suspends and restores a user", async () => {
    const { accounts } = fakeApi({ user: boss, users: [adminUser()] });
    const user = await openAdmin();

    await user.click(await screen.findByRole("button", { name: "Suspend Ada Lovelace" }));
    await user.click(within(screen.getByRole("dialog", { name: "Suspend Ada Lovelace?" })).getByRole("button", { name: "Suspend account" }));
    expect(await screen.findByText("Suspended")).toBeInTheDocument();
    expect(accounts[0].blockedAt).not.toBeNull();

    await user.click(screen.getByRole("button", { name: "Restore Ada Lovelace" }));
    expect(await screen.findByRole("button", { name: "Suspend Ada Lovelace" })).toBeInTheDocument();
    expect(accounts[0].blockedAt).toBeNull();
  });

  it("filters links by owner and deletes one", async () => {
    const { store, fetchMock } = fakeApi({ user: boss, users: [adminUser()], links: [link({ code: "adas" }), link({ code: "anon1" })] });
    const user = await openAdmin();

    await user.click(await screen.findByRole("button", { name: "View links" }));
    expect(await screen.findByText("By Ada Lovelace")).toBeInTheDocument();
    expect(fetchMock).toHaveBeenCalledWith(expect.stringContaining("/api/admin/links?page=1&pageSize=20&q=&owner=1"), expect.anything());
    const links = await screen.findByRole("list", { name: "All links" });
    expect(within(links).queryByRole("link", { name: "/anon1" })).not.toBeInTheDocument();

    await user.click(screen.getByRole("button", { name: "Show links from everyone" }));
    await user.click(await screen.findByRole("button", { name: "Delete /anon1" }));
    await user.click(within(screen.getByRole("dialog", { name: "Delete this link /anon1?" })).getByRole("button", { name: "Delete link" }));
    await screen.findByRole("list", { name: "All links" });
    expect(store.map((l) => l.code)).toEqual(["adas"]);
  });

  it("searches users", async () => {
    fakeApi({ user: boss, users: [adminUser(), adminUser({ id: 3, name: "Linus", email: "linus@example.com" })] });
    const user = await openAdmin();

    await user.type(await screen.findByRole("searchbox", { name: "Users" }), "linus");
    await user.click(screen.getByRole("button", { name: "Search users" }));
    const users = await screen.findByRole("list", { name: "Users" });
    expect(await within(users).findByText("Linus")).toBeInTheDocument();
    expect(within(users).queryByText("Ada Lovelace")).not.toBeInTheDocument();
  });

  // jsdom has no layout, so this checks the classes. Without `w-full` the form shared one row with the heading and
  // filters, shrank to the width of its icon on a phone and pushed the Search button off the screen.
  it("gives the search form its own full-width line on phones, and a capped width from sm up", async () => {
    fakeApi({ user: boss, users: [adminUser()] });
    await openAdmin();

    const form = (await screen.findByRole("searchbox", { name: "Users" })).closest("form")!;
    expect(form).toHaveClass("w-full", "sm:w-auto", "sm:max-w-sm", "sm:flex-1");
  });

  describe("Blocked sites", () => {
    const report = (over = {}) => ({
      code: "scam1", shortUrl: "https://ovi.test/scam1", url: "https://evil.example/login", owner: null, anonymous: true,
      openReports: 2, reasons: { phishing: 2, malware: 0, spam: 0, other: 0 }, latestAt: "2026-12-03T10:00:00Z", details: [], ...over,
    });
    const lastBody = (fetchMock: { mock: { calls: unknown[][] } }, path: string) => {
      const call = [...fetchMock.mock.calls].reverse().find(([u, init]) => String(u) === path && (init as RequestInit | undefined)?.method === "POST");
      return call ? (JSON.parse(String((call[1] as RequestInit).body)) as Record<string, unknown>) : undefined;
    };

    it("blocks the site of a link after asking, and lists it under Blocked sites", async () => {
      const { fetchMock, blocked } = fakeApi({ user: boss, users: [adminUser()], links: [link({ code: "adas", url: "https://Evil.Example/phish?x=1" })] });
      const user = await openAdmin();

      await user.click(await screen.findByRole("tab", { name: "Links" }));
      await user.click(await screen.findByRole("button", { name: "Block site evil.example" }));
      const dialog = screen.getByRole("dialog", { name: "Block evil.example?" });
      expect(within(dialog).getByText(/subdomains/)).toBeInTheDocument();
      expect(blocked).toHaveLength(0); // nothing happens until it is confirmed
      await user.click(within(dialog).getByRole("button", { name: "Block site" }));

      expect(await screen.findByText("Blocked evil.example")).toBeInTheDocument();
      expect(lastBody(fetchMock, "/api/admin/blocked-sites")).toEqual({ site: "evil.example", reason: "From link /adas" });

      await user.click(screen.getByRole("tab", { name: "Blocked sites" }));
      const list = await screen.findByRole("list", { name: "Blocked sites" });
      expect(within(list).getByText("evil.example")).toBeInTheDocument();
      expect(within(list).getByText("From link /adas")).toBeInTheDocument();
      expect(within(list).getByText(/Blocked by Grace Hopper/)).toBeInTheDocument();
    });

    it("does nothing when the confirmation is cancelled", async () => {
      const { blocked } = fakeApi({ user: boss, users: [adminUser()], links: [link({ code: "adas", url: "https://evil.example/x" })] });
      const user = await openAdmin();

      await user.click(await screen.findByRole("tab", { name: "Links" }));
      await user.click(await screen.findByRole("button", { name: "Block site evil.example" }));
      await user.click(within(screen.getByRole("dialog", { name: "Block evil.example?" })).getByRole("button", { name: "Cancel" }));
      expect(blocked).toHaveLength(0);
      expect(screen.queryByText("Blocked evil.example")).not.toBeInTheDocument();
    });

    it("offers no Block button for a destination that can't be read as a site", async () => {
      fakeApi({ user: boss, users: [adminUser()], links: [link({ code: "weird", url: "not a url" })] });
      const user = await openAdmin();
      await user.click(await screen.findByRole("tab", { name: "Links" }));
      await screen.findByRole("button", { name: "Delete /weird" });
      expect(screen.queryByRole("button", { name: /^Block site/ })).not.toBeInTheDocument();
    });

    it("blocks the site of a reported link from the Reports tab", async () => {
      const { fetchMock, blocked } = fakeApi({ user: boss, users: [adminUser()], reports: [report()] });
      const user = await openAdmin();

      await user.click(await screen.findByRole("tab", { name: /^Reports/ }));
      await user.click(await screen.findByRole("button", { name: "Block site evil.example" }));
      await user.click(within(screen.getByRole("dialog", { name: "Block evil.example?" })).getByRole("button", { name: "Block site" }));

      expect(await screen.findByText("Blocked evil.example")).toBeInTheDocument();
      expect(blocked.map((b) => b.host)).toEqual(["evil.example"]);
      expect(lastBody(fetchMock, "/api/admin/blocked-sites")).toMatchObject({ reason: "From a report of /scam1" });
    });

    it("adds a site by name or by link, with a reason", async () => {
      const { fetchMock, blocked } = fakeApi({ user: boss, users: [adminUser()] });
      const user = await openAdmin();

      await user.click(await screen.findByRole("tab", { name: "Blocked sites" }));
      expect(await screen.findByText("No sites blocked here.")).toBeInTheDocument();
      const form = screen.getByRole("form", { name: "Block a site" });
      expect(within(form).getByRole("button", { name: "Block site" })).toBeDisabled();

      await user.type(within(form).getByLabelText("Site or link"), "https://Phish.Example/login");
      await user.type(within(form).getByLabelText(/Reason/), "phishing");
      await user.click(within(form).getByRole("button", { name: "Block site" }));

      expect(await screen.findByText("Blocked phish.example")).toBeInTheDocument();
      expect(blocked.map((b) => [b.host, b.reason])).toEqual([["phish.example", "phishing"]]);
      expect(lastBody(fetchMock, "/api/admin/blocked-sites")).toEqual({ site: "https://Phish.Example/login", reason: "phishing" });
      // The form is cleared and the new site is listed.
      expect(within(form).getByLabelText("Site or link")).toHaveValue("");
      expect(within(await screen.findByRole("list", { name: "Blocked sites" })).getByText("phish.example")).toBeInTheDocument();
    });

    it("shows the server's reason when a site can't be blocked, and keeps what was typed", async () => {
      fakeApi({ user: boss, users: [adminUser()], blockedSites: [{ id: 1, host: "evil.example", reason: null, createdAt: "2026-12-01T10:00:00Z", blockedBy: null }] });
      const user = await openAdmin();

      await user.click(await screen.findByRole("tab", { name: "Blocked sites" }));
      const form = await screen.findByRole("form", { name: "Block a site" });
      const field = within(form).getByLabelText("Site or link");

      await user.type(field, "com");
      await user.click(within(form).getByRole("button", { name: "Block site" }));
      expect(await screen.findByRole("alert")).toHaveTextContent("That isn't a site name");
      expect(field).toHaveValue("com");

      await user.clear(field);
      await user.type(field, "sub.evil.example");
      await user.click(within(form).getByRole("button", { name: "Block site" }));
      await waitFor(() => expect(screen.getByRole("alert")).toHaveTextContent("That site is already blocked."));
    });

    it("unblocks a site after asking", async () => {
      const { blocked } = fakeApi({
        user: boss, users: [adminUser()],
        blockedSites: [{ id: 7, host: "evil.example", reason: "phishing", createdAt: "2026-12-01T10:00:00Z", blockedBy: null }],
      });
      const user = await openAdmin();

      await user.click(await screen.findByRole("tab", { name: "Blocked sites" }));
      const list = await screen.findByRole("list", { name: "Blocked sites" });
      expect(within(list).getByText("phishing")).toBeInTheDocument();
      expect(within(list).getByText(/^Blocked ·/)).toBeInTheDocument(); // no admin name when the API key did it

      await user.click(within(list).getByRole("button", { name: "Unblock evil.example" }));
      await user.click(within(screen.getByRole("dialog", { name: "Unblock evil.example?" })).getByRole("button", { name: "Unblock site" }));

      expect(await screen.findByText("Unblocked evil.example")).toBeInTheDocument();
      expect(blocked).toHaveLength(0);
      expect(await screen.findByText("No sites blocked here.")).toBeInTheDocument();
    });

    it("marks links on a blocked site, and no longer offers to block it again", async () => {
      fakeApi({
        user: boss, users: [adminUser()],
        links: [link({ code: "dead", url: "https://www.evil.example/x" }), link({ code: "live", url: "https://fine.example/" })],
        blockedSites: [{ id: 1, host: "evil.example", reason: null, createdAt: "2026-12-01T10:00:00Z", blockedBy: null }],
        reports: [report()],
      });
      const user = await openAdmin();

      await user.click(await screen.findByRole("tab", { name: "Links" }));
      const links = await screen.findByRole("list", { name: "All links" });
      const [dead, live] = within(links).getAllByRole("listitem");
      expect(within(dead).getByText("Site blocked")).toBeInTheDocument();
      expect(within(dead).queryByText("Active")).not.toBeInTheDocument();
      expect(within(dead).queryByRole("button", { name: /^Block site/ })).not.toBeInTheDocument();
      expect(within(live).queryByText("Site blocked")).not.toBeInTheDocument();
      expect(within(live).getByRole("button", { name: "Block site fine.example" })).toBeInTheDocument();

      await user.click(screen.getByRole("tab", { name: /^Reports/ }));
      const reported = await screen.findByRole("list", { name: "Reported links" });
      expect(within(reported).getByText("Site blocked")).toBeInTheDocument();
      expect(within(reported).queryByRole("button", { name: /^Block site/ })).not.toBeInTheDocument();
    });

    it("lists the sites blocked in the server settings, read-only", async () => {
      fakeApi({ user: boss, users: [adminUser()], configuredBlockedHosts: ["spam.example", "bad.test"] });
      const user = await openAdmin();

      await user.click(await screen.findByRole("tab", { name: "Blocked sites" }));
      const settings = await screen.findByRole("list", { name: "Sites blocked in the server settings" });
      expect(within(settings).getAllByRole("listitem").map((li) => li.textContent)).toEqual(["spam.example", "bad.test"]);
      expect(screen.getByText(/can only be changed there/)).toBeInTheDocument();
      expect(within(settings).queryByRole("button")).not.toBeInTheDocument();
    });
  });
});
