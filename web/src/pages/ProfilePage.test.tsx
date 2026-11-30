import { render, screen, within } from "@testing-library/react";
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
});
