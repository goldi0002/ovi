import { render, screen, waitFor, within } from "@testing-library/react";
import userEvent from "@testing-library/user-event";
import { App } from "@/App";
import { fakeApi } from "../support/fakeApi";
import type { BioPage } from "@/api";

const ada = { name: "Ada Lovelace", email: "ada@example.com", provider: "google" as const, isAdmin: false };

const page = (over: Partial<BioPage> = {}): BioPage => ({
  handle: "ada",
  pageUrl: "https://getovi.link/b/ada",
  title: "Ada Lovelace",
  description: "Maths and engines",
  updatedAt: "2026-11-30T12:00:00Z",
  entries: [
    { id: 1, label: "Blog", url: "https://blog.example.com/", clicks: 3 },
    { id: 2, label: "Talks", url: "https://talks.example.com/", clicks: 1 },
  ],
  ...over,
});

async function openProfile() {
  window.history.replaceState(null, "", "/profile");
  render(<App />);
  await within(screen.getByRole("banner")).findByRole("button", { name: /^(Sign in|Account)$/ });
}

describe("Link in bio card", () => {
  it("invites a signed-in user to make a page", async () => {
    fakeApi({ user: ada });
    await openProfile();
    expect(await screen.findByText(/No page yet/)).toBeInTheDocument();
    expect(screen.getByRole("button", { name: "Create page" })).toBeInTheDocument();
  });

  it("shows the address and every entry with its clicks", async () => {
    fakeApi({ user: ada, bio: page() });
    await openProfile();
    const list = within(await screen.findByRole("list", { name: "Links on your page" }));
    expect(list.getAllByRole("listitem")).toHaveLength(2);
    expect(list.getByText("Blog")).toBeInTheDocument();
    expect(list.getByText("3 clicks")).toBeInTheDocument();
    expect(list.getByText("1 click")).toBeInTheDocument();
    expect(screen.getByRole("link", { name: /getovi.link\/b\/ada/ })).toHaveAttribute("href", "https://getovi.link/b/ada");
    expect(screen.getByRole("button", { name: "Copy page link" })).toBeInTheDocument();
    expect(screen.getByText(/4 clicks on your links/)).toBeInTheDocument();
  });

  it("makes a page from the editor", async () => {
    const { bioState } = fakeApi({ user: ada });
    await openProfile();
    const user = userEvent.setup();

    await user.click(await screen.findByRole("button", { name: "Create page" }));
    const dialog = within(screen.getByRole("dialog", { name: "Create your page" }));
    await user.type(dialog.getByLabelText("Page address"), "Ada");
    await user.type(dialog.getByLabelText("Title"), "Ada Lovelace");
    await user.type(dialog.getByLabelText("Label for link 1"), "Blog");
    await user.type(dialog.getByLabelText("Address for link 1"), "https://blog.example.com/");
    await user.click(dialog.getByRole("button", { name: "Add link" }));
    await user.type(dialog.getByLabelText("Label for link 2"), "Shop");
    await user.type(dialog.getByLabelText("Address for link 2"), "https://shop.example.com/");
    await user.click(dialog.getByRole("button", { name: "Save page" }));

    await waitFor(() => expect(bioState.page?.entries.map((e) => e.label)).toEqual(["Blog", "Shop"]));
    expect(bioState.page?.handle).toBe("ada");
    await waitFor(() => expect(screen.queryByRole("dialog")).not.toBeInTheDocument());
    expect(within(screen.getByRole("list", { name: "Links on your page" })).getAllByRole("listitem")).toHaveLength(2);
  });

  it("shows the server's problems next to the fields", async () => {
    const { bioState } = fakeApi({ user: ada });
    await openProfile();
    const user = userEvent.setup();

    await user.click(await screen.findByRole("button", { name: "Create page" }));
    const dialog = within(screen.getByRole("dialog"));
    await user.type(dialog.getByLabelText("Page address"), "ab");
    await user.type(dialog.getByLabelText("Address for link 1"), "ftp://nope");
    await user.click(dialog.getByRole("button", { name: "Save page" }));

    expect(await dialog.findByText(/The handle must be 3 to 32/)).toBeInTheDocument();
    expect(dialog.getByText("Give the page a title of 1 to 60 characters.")).toBeInTheDocument();
    expect(dialog.getByText(/starting with http/)).toBeInTheDocument();
    expect(dialog.getByLabelText("Page address")).toHaveAttribute("aria-invalid", "true");
    expect(bioState.page).toBeNull();
  });

  it("says when the handle is taken", async () => {
    fakeApi({ user: ada });
    await openProfile();
    const user = userEvent.setup();
    await user.click(await screen.findByRole("button", { name: "Create page" }));
    const dialog = within(screen.getByRole("dialog"));
    await user.type(dialog.getByLabelText("Page address"), "taken");
    await user.type(dialog.getByLabelText("Title"), "T");
    await user.type(dialog.getByLabelText("Label for link 1"), "L");
    await user.type(dialog.getByLabelText("Address for link 1"), "https://a.example.com/");
    await user.click(dialog.getByRole("button", { name: "Save page" }));
    expect(await dialog.findByRole("alert")).toHaveTextContent("is taken");
  });

  it("edits, reorders and removes entries, keeping the id (and so the count) of those that stay", async () => {
    const { bioState } = fakeApi({ user: ada, bio: page() });
    await openProfile();
    const user = userEvent.setup();

    await user.click(await screen.findByRole("button", { name: "Edit page" }));
    const dialog = within(screen.getByRole("dialog", { name: "Edit your page" }));
    expect(dialog.getByLabelText("Label for link 1")).toHaveValue("Blog");
    expect(dialog.getByRole("button", { name: "Move link 1 up" })).toBeDisabled();
    await user.click(dialog.getByRole("button", { name: "Move link 1 down" }));
    expect(dialog.getByLabelText("Label for link 1")).toHaveValue("Talks");
    await user.click(dialog.getByRole("button", { name: "Remove link 1" }));
    expect(dialog.getByRole("button", { name: "Remove link 1" })).toBeDisabled();
    await user.click(dialog.getByRole("button", { name: "Save page" }));

    await waitFor(() => expect(bioState.page?.entries).toEqual([{ id: 1, label: "Blog", url: "https://blog.example.com/", clicks: 3 }]));
  });

  it("stops adding links at twenty", async () => {
    fakeApi({ user: ada, bio: page({ entries: Array.from({ length: 20 }, (_, i) => ({ id: i + 1, label: `L${i}`, url: `https://a.example.com/${i}`, clicks: 0 })) }) });
    await openProfile();
    const user = userEvent.setup();
    await user.click(await screen.findByRole("button", { name: "Edit page" }));
    expect(within(screen.getByRole("dialog")).getByRole("button", { name: "Add link" })).toBeDisabled();
  });

  it("deletes the page only after confirmation", async () => {
    const { bioState } = fakeApi({ user: ada, bio: page() });
    await openProfile();
    const user = userEvent.setup();

    await user.click(await screen.findByRole("button", { name: "Delete page" }));
    await user.click(within(screen.getByRole("dialog")).getByRole("button", { name: "Cancel" }));
    expect(bioState.page).not.toBeNull();

    await user.click(screen.getByRole("button", { name: "Delete page" }));
    await user.click(within(screen.getByRole("dialog")).getByRole("button", { name: "Delete page" }));
    await waitFor(() => expect(bioState.page).toBeNull());
    expect(await screen.findByText(/No page yet/)).toBeInTheDocument();
  });
});

describe("Public link-in-bio page", () => {
  async function openPage(path: string) {
    window.history.replaceState(null, "", path);
    render(<App />);
  }

  it("lists the entries as links that go through Ovi", async () => {
    fakeApi({ user: null, bio: page() });
    await openPage("/b/ada");
    expect(await screen.findByRole("heading", { name: "Ada Lovelace" })).toBeInTheDocument();
    expect(screen.getByText("Maths and engines")).toBeInTheDocument();
    const links = within(screen.getByRole("list", { name: "Links" })).getAllByRole("link");
    expect(links.map((l) => l.getAttribute("href"))).toEqual(["/b/ada/1", "/b/ada/2"]);
    expect(links[0]).toHaveTextContent("blog.example.com");
    expect(links[0]).not.toHaveTextContent("https://");
    expect(links[0]).toHaveAttribute("rel", "nofollow noopener");
    // The title is set in an effect after the page renders, so wait for it rather than assume it is there yet.
    await waitFor(() => expect(document.title).toBe("Ada Lovelace · Ovi"));
  });

  it("says so when there is no such page", async () => {
    fakeApi({ user: null });
    await openPage("/b/nobody");
    expect(await screen.findByRole("heading", { name: "No page here" })).toBeInTheDocument();
  });

  it("is only a page for a handle-shaped path", async () => {
    fakeApi({ user: null, bio: page() });
    await openPage("/b/ada/1");
    expect(screen.queryByRole("list", { name: "Links" })).not.toBeInTheDocument();
  });
});
