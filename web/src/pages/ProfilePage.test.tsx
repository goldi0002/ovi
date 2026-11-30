import { render, screen, waitFor, within } from "@testing-library/react";
import userEvent from "@testing-library/user-event";
import { App } from "../App";
import { fakeApi, link } from "../test/fakeApi";

const ada = { name: "Ada Lovelace", email: "ada@example.com", provider: "google" as const, isAdmin: false };

async function openProfile() {
  window.history.replaceState(null, "", "/profile");
  render(<App />);
  await within(screen.getByRole("banner")).findByRole("button", { name: /^(Sign in|Account)$/ });
}

describe("Profile page", () => {
  it("shows the account and totals for the user's links", async () => {
    fakeApi({
      user: ada,
      links: [
        link({ code: "one1234", clicks: 5 }),
        link({ code: "two1234", clicks: 2 }),
        link({ code: "old1234", clicks: 1, expiresAt: "2020-01-01T00:00:00Z" }),
      ],
    });
    await openProfile();

    await screen.findByRole("heading", { name: "Ada Lovelace" });
    const main = within(screen.getByRole("main"));
    expect(main.getByText("ada@example.com")).toBeInTheDocument();
    expect(main.getByText("Signed in with Google")).toBeInTheDocument();
    expect(main.getByText("Links").closest("div")).toHaveTextContent("3");
    expect(main.getByText("Active links").closest("div")).toHaveTextContent("2");
    expect(main.getByText("Total clicks").closest("div")).toHaveTextContent("8");
    expect(main.getByText("Member since")).toBeInTheDocument();
    expect(document.title).toBe("Profile · Ovi");
  });

  it("marks an admin account", async () => {
    fakeApi({ user: { ...ada, isAdmin: true } });
    await openProfile();
    expect(await screen.findByRole("heading", { name: /Ada Lovelace/ })).toHaveTextContent("Admin");
  });

  it("asks visitors to sign in, without calling the profile API", async () => {
    const { fetchMock } = fakeApi();
    await openProfile();
    expect(screen.getByRole("heading", { name: "Sign in to see your profile" })).toBeInTheDocument();
    expect(fetchMock.mock.calls.some(([u]) => String(u) === "/api/profile")).toBe(false);
  });

  it("explains that the API key has no profile", async () => {
    window.history.replaceState(null, "", "/profile");
    const { fetchMock } = fakeApi({ apiKey: "good-key" });
    localStorage.setItem("ovi.apiKey", "good-key");
    sessionStorage.setItem("ovi.apiKey", "good-key");
    render(<App />);
    expect(await screen.findByRole("heading", { name: "The API key has no profile" })).toBeInTheDocument();
    expect(fetchMock.mock.calls.some(([u]) => String(u) === "/api/profile")).toBe(false);
  });

  it("is reachable from the account menu and from Settings", async () => {
    fakeApi({ user: ada });
    window.history.replaceState(null, "", "/links");
    render(<App />);
    const user = userEvent.setup();

    await user.click(await within(screen.getByRole("banner")).findByRole("button", { name: "Account" }));
    await user.click(screen.getByRole("menuitem", { name: "Profile" }));
    expect(await screen.findByRole("heading", { name: "Profile" })).toBeInTheDocument();
    expect(window.location.pathname).toBe("/profile");

    window.history.replaceState(null, "", "/links");
    window.dispatchEvent(new Event("ovi:navigate"));
    await user.click(screen.getAllByRole("button", { name: "Settings" })[0]!);
    await user.click(await screen.findByRole("link", { name: "View profile" }));
    expect(window.location.pathname).toBe("/profile");
  });

  describe("API keys", () => {
    const key = (over = {}) => ({ id: 1, name: "CLI", prefix: "ovi_ab12", createdAt: "2026-11-01T10:00:00Z", lastUsedAt: null, ...over });

    it("lists keys by name and prefix, never the whole key", async () => {
      fakeApi({ user: ada, apiKeys: [key(), key({ id: 2, name: "CI", lastUsedAt: new Date(Date.now() - 3600e3 * 5).toISOString() })] });
      await openProfile();
      const list = within(await screen.findByRole("list", { name: "Your API keys" }));
      expect(list.getAllByRole("listitem")).toHaveLength(2);
      expect(list.getByText("CLI")).toBeInTheDocument();
      expect(list.getAllByText("ovi_ab12…")).toHaveLength(2);
      expect(list.getByText(/Never used/)).toBeInTheDocument();
      expect(list.getByText(/Last used/)).toBeInTheDocument();
    });

    it("says so when there are no keys", async () => {
      fakeApi({ user: ada });
      await openProfile();
      expect(await screen.findByText(/No keys yet/)).toBeInTheDocument();
    });

    it("creates a key, shows it once with a copy button, and then only the prefix", async () => {
      const { keys } = fakeApi({ user: ada });
      await openProfile();
      const user = userEvent.setup();

      await user.click(await screen.findByRole("button", { name: "Create key" }));
      await user.type(screen.getByLabelText("Name"), "  Laptop ");
      await user.click(within(screen.getByRole("dialog")).getByRole("button", { name: "Create key" }));

      const shown = await screen.findByRole("dialog", { name: "Copy your new key" });
      const fullKey = (within(shown).getByLabelText("Your new API key") as HTMLInputElement).value;
      expect(fullKey).toMatch(/^ovi_/);
      expect(within(shown).getByText(/only time the key is shown/)).toBeInTheDocument();
      expect(within(shown).getByRole("button", { name: "Copy API key" })).toBeInTheDocument();
      expect(keys).toHaveLength(1);
      expect(keys[0]!.name).toBe("Laptop");

      await user.click(within(shown).getByRole("button", { name: "Done" }));
      expect(screen.queryByRole("dialog")).not.toBeInTheDocument();
      const list = within(screen.getByRole("list", { name: "Your API keys" }));
      expect(list.getByText("Laptop")).toBeInTheDocument();
      expect(document.body).not.toHaveTextContent(fullKey);
    });

    it("needs a name", async () => {
      const { keys } = fakeApi({ user: ada });
      await openProfile();
      const user = userEvent.setup();
      await user.click(await screen.findByRole("button", { name: "Create key" }));
      await user.click(within(screen.getByRole("dialog")).getByRole("button", { name: "Create key" }));
      expect(screen.getByRole("alert")).toHaveTextContent("Give the key a name");
      expect(keys).toHaveLength(0);
    });

    it("asks before revoking, and revokes only on confirmation", async () => {
      const { keys } = fakeApi({ user: ada, apiKeys: [key()] });
      await openProfile();
      const user = userEvent.setup();

      await user.click(await screen.findByRole("button", { name: "Revoke CLI" }));
      await user.click(within(screen.getByRole("dialog")).getByRole("button", { name: "Cancel" }));
      expect(keys).toHaveLength(1);

      await user.click(screen.getByRole("button", { name: "Revoke CLI" }));
      await user.click(within(screen.getByRole("dialog")).getByRole("button", { name: "Revoke key" }));
      await waitFor(() => expect(keys).toHaveLength(0));
      expect(await screen.findByText(/No keys yet/)).toBeInTheDocument();
    });

    it("stops offering new keys at five", async () => {
      fakeApi({ user: ada, apiKeys: [1, 2, 3, 4, 5].map((id) => key({ id, name: `k${id}` })) });
      await openProfile();
      expect(await screen.findByRole("button", { name: "Create key" })).toBeDisabled();
      expect(screen.getByText(/the most an account can have/)).toBeInTheDocument();
    });
  });
});
