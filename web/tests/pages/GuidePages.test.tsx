import { render, screen, waitFor, within } from "@testing-library/react";
import userEvent from "@testing-library/user-event";
import { App } from "@/App";
import { fakeApi } from "../support/fakeApi";
import { PAGES } from "@/router";
import { SOURCE_URL } from "@/pages/GuidePages";

async function open(path: string) {
  fakeApi({ user: null });
  window.history.replaceState(null, "", path);
  render(<App />);
  await within(screen.getByRole("banner")).findByRole("button", { name: /^(Sign in|Account)$/ });
  return userEvent.setup();
}

describe("QR code generator page", () => {
  it("explains itself and makes a link with a QR code without an account", async () => {
    const user = await open(PAGES.qrCodeGenerator);
    expect(screen.getByRole("heading", { level: 1, name: "Free QR code generator" })).toBeInTheDocument();
    await waitFor(() => expect(document.title).toBe("Free QR code generator · Ovi"));
    expect(screen.getByText(/expire after/)).toHaveTextContent("30 days");

    await user.type(screen.getByLabelText("Long URL"), "https://example.com/menu");
    await user.click(screen.getByRole("button", { name: "Shorten URL" }));

    const result = await screen.findByRole("region", { name: "New short link" });
    expect(within(result).getByRole("img", { name: /QR code for/ })).toBeInTheDocument();
  });

  it("tells a visitor what signing in adds after their first link, and not once dismissed", async () => {
    localStorage.clear();
    const user = await open(PAGES.qrCodeGenerator);
    expect(screen.queryByRole("region", { name: "Sign in benefits" })).not.toBeInTheDocument();

    await user.type(screen.getByLabelText("Long URL"), "https://example.com/menu");
    await user.click(screen.getByRole("button", { name: "Shorten URL" }));
    const note = await screen.findByRole("region", { name: "Sign in benefits" });
    expect(within(note).getByRole("heading", { name: "Get more from your links" })).toBeInTheDocument();

    await user.click(within(note).getByRole("button", { name: "Not now" }));
    expect(screen.queryByRole("region", { name: "Sign in benefits" })).not.toBeInTheDocument();
    localStorage.clear();
  });

  it("lets a visitor open the sign-in dialog from the advice about printing", async () => {
    const user = await open(PAGES.qrCodeGenerator);
    await user.click(screen.getByRole("button", { name: "sign in" }));
    expect(screen.getByRole("dialog")).toBeInTheDocument();
  });
});

describe("Self-hosting page", () => {
  it("shows the commands and links to the source", async () => {
    await open(PAGES.selfHost);
    expect(screen.getByRole("heading", { level: 1, name: "Self-host a URL shortener" })).toBeInTheDocument();
    await waitFor(() => expect(document.title).toBe("Self-host a URL shortener with Docker Compose · Ovi"));
    expect(screen.getByText(/^curl -O .*docker compose up -d$/s, { selector: "code" })).toBeInTheDocument();
    expect(screen.getByRole("link", { name: "View the source on GitHub" })).toHaveAttribute("href", SOURCE_URL);
    expect(screen.getByRole("link", { name: "Read the setup guide" })).toHaveAttribute("href", "https://goldi0002.github.io/ovi/self-host/");
    expect(screen.getByText(/ReverseProxy__KnownNetworks__0/, { selector: "code" })).toBeInTheDocument();
    expect(screen.getByText(/pg_dump/, { selector: "code" })).toBeInTheDocument();
  });
});

describe("UTM link builder page", () => {
  it("tags a URL and shortens it without an account", async () => {
    const user = await open(PAGES.utmBuilder);
    expect(screen.getByRole("heading", { level: 1, name: "Free UTM link builder" })).toBeInTheDocument();
    await waitFor(() => expect(document.title).toBe("UTM link builder · Ovi"));
    await user.type(screen.getByPlaceholderText("Paste a long link"), "https://example.com/page");
    // The tags are what this page is about, so they start unfolded.
    expect(screen.getByRole("button", { name: /Campaign tags/ })).toHaveAttribute("aria-expanded", "true");
    await user.type(screen.getByLabelText(/^Source/), "newsletter");
    expect(screen.getByText(/utm_source=newsletter/)).toBeInTheDocument();
  });
});

describe("Bitly alternative page", () => {
  it("says what Ovi lacks as well as what it does", async () => {
    await open(PAGES.bitlyAlternative);
    expect(screen.getByRole("heading", { level: 1, name: /A Bitly alternative/ })).toBeInTheDocument();
    await waitFor(() => expect(document.title).toBe("An open-source Bitly alternative · Ovi"));
    expect(screen.getByRole("row", { name: /^Short links .* 5 a month$/ })).toBeInTheDocument();
    expect(screen.getByRole("link", { name: "pricing page" })).toHaveAttribute("href", "https://bitly.com/pages/pricing");
    expect(screen.getByRole("heading", { level: 2, name: "Where a hosted service may suit you better" })).toBeInTheDocument();
    expect(screen.getByRole("link", { name: "Run your own copy" })).toHaveAttribute("href", PAGES.selfHost);
  });
});

describe("Links between the pages", () => {
  it("reaches both guides and the source from the home page", async () => {
    await open(PAGES.home);
    const more = within(await screen.findByRole("navigation", { name: "More" }));
    expect(more.getByRole("link", { name: "QR code generator" })).toHaveAttribute("href", PAGES.qrCodeGenerator);
    expect(more.getByRole("link", { name: "Self-host Ovi" })).toHaveAttribute("href", PAGES.selfHost);
    expect(more.getByRole("link", { name: "UTM link builder" })).toHaveAttribute("href", PAGES.utmBuilder);
    expect(more.getByRole("link", { name: "Bitly alternative" })).toHaveAttribute("href", PAGES.bitlyAlternative);
    expect(more.getByRole("link", { name: "API" })).toHaveAttribute("href", PAGES.apiDocs);
    expect(more.getByRole("link", { name: "Bulk URL shortener" })).toHaveAttribute("href", PAGES.bulkShortener);
    expect(more.getByRole("link", { name: "Source code" })).toHaveAttribute("href", SOURCE_URL);
  });

  it("is known to the service worker", async () => {
    const sw = (await import("../../public/sw.js?raw")).default;
    expect(sw).toContain('"/qr-code-generator"');
    expect(sw).toContain('"/self-host"');
    expect(sw).toContain('"/utm-link-builder"');
    expect(sw).toContain('"/bitly-alternative"');
    expect(sw).toContain('"/url-shortener-api"');
    expect(sw).toContain('"/bulk-url-shortener"');
  });
});

describe("Bulk URL shortener page", () => {
  it("opens on the bulk form and asks a visitor to sign in", async () => {
    await open(PAGES.bulkShortener);
    expect(screen.getByRole("heading", { level: 1, name: "Bulk URL shortener" })).toBeInTheDocument();
    await waitFor(() => expect(document.title).toBe("Bulk URL shortener · Ovi"));
    expect(screen.getByText("Shorten up to 25 links at once")).toBeVisible();
    expect(screen.queryByRole("textbox", { name: "Long URL" })).not.toBeInTheDocument();
  });

  it("shortens a signed-in user's list and shows the results", async () => {
    fakeApi({ user: { name: "Ada Lovelace", email: "ada@example.com", provider: "google", isAdmin: false } });
    window.history.replaceState(null, "", PAGES.bulkShortener);
    render(<App />);
    const user = userEvent.setup();

    await user.click(await screen.findByRole("textbox", { name: "Long URLs (one per line)" }));
    await user.paste("https://a.test\nhttps://b.test");
    await user.click(screen.getByRole("button", { name: "Shorten 2 URLs" }));

    expect(await screen.findByRole("heading", { name: "2 links shortened" })).toBeInTheDocument();
    expect(screen.getByRole("button", { name: "Download CSV" })).toBeInTheDocument();
  });
});

describe("API docs page", () => {
  it("explains keys and shows curl examples for the address it is served from", async () => {
    await open(PAGES.apiDocs);
    expect(screen.getByRole("heading", { level: 1, name: "A free URL shortener API" })).toBeInTheDocument();
    await waitFor(() => expect(document.title).toBe("URL shortener API · Ovi"));
    for (const heading of ["Get a key", "Shorten a link", "List, read and measure", "Change or delete a link", "Errors and limits"])
      expect(screen.getByRole("heading", { level: 2, name: heading })).toBeInTheDocument();
    expect(screen.getByText(/curl -X POST .*\/api\/links/)).toHaveTextContent(window.location.origin);
    expect(screen.getAllByText(/X-Api-Key: \$OVI_KEY/).length).toBeGreaterThan(0);
    // Long commands are broken over lines that still paste into a shell as one command.
    expect(screen.getByText(/curl -X POST .*\/api\/links/).textContent).toMatch(/\/api\/links \\\n  -H .* \\\n  -d /);
    expect(screen.getAllByRole("button", { name: "Copy this code" })).toHaveLength(document.querySelectorAll("pre").length);
  });

  it("asks a visitor to sign in to make a key, and sends a signed-in user to their profile", async () => {
    const user = await open(PAGES.apiDocs);
    await user.click(screen.getByRole("button", { name: "Sign in to make an API key" }));
    expect(screen.getByRole("dialog")).toBeInTheDocument();
  });

  it("links a signed-in user to the profile page", async () => {
    fakeApi({ user: { name: "Ada Lovelace", email: "ada@example.com", provider: "google", isAdmin: false } });
    window.history.replaceState(null, "", PAGES.apiDocs);
    render(<App />);
    expect(await screen.findByRole("link", { name: "Make an API key" })).toHaveAttribute("href", PAGES.profile);
  });
});
