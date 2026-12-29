import { render, screen, waitFor, within } from "@testing-library/react";
import userEvent from "@testing-library/user-event";
import { App } from "@/App";
import { fakeApi } from "../support/fakeApi";

async function open(path = "/") {
  const api = fakeApi({ user: null });
  window.history.replaceState(null, "", path);
  render(<App />);
  await screen.findByLabelText("Long URL");
  return { ...api, u: userEvent.setup() };
}

async function shorten(u: ReturnType<typeof userEvent.setup>, url: string) {
  await u.type(screen.getByLabelText("Long URL"), url);
  await u.click(screen.getByRole("button", { name: "Shorten URL" }));
}

describe("Shortening a link", () => {
  it("adds the https:// people leave off, with and without campaign tags", async () => {
    const { store, u } = await open();
    await shorten(u, "example.com/menu");
    await screen.findByRole("region", { name: "New short link" });
    expect(store[0].url).toBe("https://example.com/menu");

    await u.type(screen.getByLabelText("Long URL"), "example.com/sale");
    await u.click(screen.getByRole("button", { name: "Campaign tags" }));
    await u.type(screen.getByLabelText(/Source/), "x");
    expect(screen.getByText(/Will shorten:/)).toHaveTextContent("https://example.com/sale?utm_source=x");
  });

  it("explains text that isn't an address, without calling the server, until it is changed", async () => {
    const { store, u } = await open();
    await shorten(u, "hello there");
    expect(await screen.findByRole("alert")).toHaveTextContent("That doesn't look like a web address. Try something like example.com/page.");
    const box = screen.getByLabelText("Long URL");
    expect(box).toHaveFocus();
    expect(box).toHaveAttribute("aria-invalid", "true");
    expect(box).toHaveAccessibleDescription(/web address/);
    expect(store).toHaveLength(0);
    await u.type(box, "x");
    expect(box).not.toHaveAttribute("aria-invalid");
  });

  it("brings the new link into view with Copy ready to press", async () => {
    const scroll = vi.spyOn(Element.prototype, "scrollIntoView");
    const { u } = await open();
    await shorten(u, "https://example.com/a");
    const result = await screen.findByRole("region", { name: "New short link" });
    expect(scroll.mock.contexts).toContain(result);
    expect(within(result).getByRole("button", { name: /^Copy/ })).toHaveFocus();
    scroll.mockRestore();
  });

  it("shares the new link on X and WhatsApp, and through the device where it can", async () => {
    const share = vi.fn().mockRejectedValue(new DOMException("closed", "AbortError"));
    Object.defineProperty(navigator, "share", { value: share, configurable: true });
    const { store, u } = await open();
    await shorten(u, "https://example.com/a");
    const result = await screen.findByRole("region", { name: "New short link" });
    const short = store[0].shortUrl;
    await u.click(within(result).getByRole("button", { name: `Share ${short}` }));
    const x = screen.getByRole("menuitem", { name: "Post on X" });
    expect(x).toHaveAttribute("href", `https://x.com/intent/post?url=${encodeURIComponent(short)}`);
    expect(x).toHaveAttribute("target", "_blank");
    expect(screen.getByRole("menuitem", { name: "Send on WhatsApp" })).toHaveAttribute("href", `https://wa.me/?text=${encodeURIComponent(short)}`);
    await u.click(screen.getByRole("menuitem", { name: "More apps…" }));
    expect(share).toHaveBeenCalledWith({ url: short });
    // @ts-expect-error put jsdom back as it was
    delete navigator.share;
  });

  it("leaves the device's share sheet out where the browser has none", async () => {
    const { u } = await open();
    await shorten(u, "https://example.com/a");
    await u.click(await screen.findByRole("button", { name: /^Share/ }));
    expect(screen.getAllByRole("menuitem")).toHaveLength(2);
  });
});

describe("Pages that led nowhere", () => {
  it("offers only Sign in on My Links to a visitor", async () => {
    fakeApi({ user: null });
    window.history.replaceState(null, "", "/links");
    render(<App />);
    await screen.findByRole("heading", { name: "Sign in to see your links" });
    expect(screen.queryByRole("link", { name: "New link" })).toBeNull();
  });

  it("gives a missing bio page a heading, a title and a way on", async () => {
    fakeApi({ user: null });
    window.history.replaceState(null, "", "/b/nobody");
    render(<App />);
    expect(await screen.findByRole("heading", { level: 1, name: "No page here" })).toBeInTheDocument();
    expect(screen.getByRole("link", { name: "Make a short link" })).toHaveAttribute("href", "/");
    await waitFor(() => expect(document.title).toBe("No page here · Ovi"));
  });
});
