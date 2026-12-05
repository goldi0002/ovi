import { render, screen } from "@testing-library/react";
import userEvent from "@testing-library/user-event";
import { describe, expect, it } from "vitest";
import { App } from "@/App";
import { fakeApi } from "../support/fakeApi";

const ada = { name: "Ada Lovelace", email: "ada@example.com", provider: "google" as const, isAdmin: false };

async function open(user: typeof ada | null) {
  const api = fakeApi({ user });
  window.history.replaceState(null, "", "/");
  render(<App />);
  await screen.findByLabelText("Long URL");
  return { ...api, u: userEvent.setup() };
}

describe("Campaign tags on the create card", () => {
  it("adds the filled-in tags to the destination, keeping the query and fragment", async () => {
    const { store, u } = await open(ada);
    await u.type(screen.getByLabelText("Long URL"), "https://example.com/shop?ref=1#deals");
    await u.click(screen.getByRole("button", { name: "Campaign tags" }));
    await u.type(screen.getByLabelText(/Source/), "news letter");
    await u.type(screen.getByLabelText(/Campaign \(/), "spring");
    expect(screen.getByText(/Will shorten:/)).toHaveTextContent("https://example.com/shop?ref=1&utm_source=news%20letter&utm_campaign=spring#deals");

    await u.click(screen.getByRole("button", { name: "Shorten URL" }));
    await screen.findByRole("region", { name: "New short link" });
    expect(store[0].url).toBe("https://example.com/shop?ref=1&utm_source=news%20letter&utm_campaign=spring#deals");
    // The tags stay for the next link; the URL box clears.
    expect(screen.getByLabelText(/Source/)).toHaveValue("news letter");
    expect(screen.getByLabelText("Long URL")).toHaveValue("");
  });

  it("works without an account too", async () => {
    const { store, u } = await open(null);
    await u.type(screen.getByLabelText("Long URL"), "https://example.com/");
    await u.click(screen.getByRole("button", { name: "Campaign tags" }));
    await u.type(screen.getByLabelText(/Medium/), "email");
    await u.click(screen.getByRole("button", { name: "Shorten URL" }));
    await screen.findByRole("region", { name: "New short link" });
    expect(store[0].url).toBe("https://example.com/?utm_medium=email");
  });

  it("sends the URL untouched when the section is closed or every field is empty", async () => {
    const { store, u } = await open(ada);
    await u.type(screen.getByLabelText("Long URL"), "https://example.com/plain");
    await u.click(screen.getByRole("button", { name: "Campaign tags" }));
    expect(screen.queryByText(/Will shorten:/)).not.toBeInTheDocument();
    await u.click(screen.getByRole("button", { name: "Shorten URL" }));
    await screen.findByRole("region", { name: "New short link" });
    expect(store[0].url).toBe("https://example.com/plain");
  });

  it("explains when the tags push the link over the length limit, without calling the server", async () => {
    const { store, u } = await open(ada);
    const long = `https://example.com/${"a".repeat(2000)}`;
    await u.click(screen.getByLabelText("Long URL"));
    await u.paste(long);
    await u.click(screen.getByRole("button", { name: "Campaign tags" }));
    await u.type(screen.getByLabelText(/Source/), "x".repeat(60));
    await u.click(screen.getByRole("button", { name: "Shorten URL" }));
    expect(await screen.findByRole("alert")).toHaveTextContent(/with the campaign tags added. The limit is 2048/);
    expect(store).toHaveLength(0);
  });

  it("doesn't blame campaign tags for a long URL when none are applied", async () => {
    const { u } = await open(ada);
    await u.click(screen.getByLabelText("Long URL"));
    await u.paste(`https://example.com/${"a".repeat(2100)}`);
    await u.click(screen.getByRole("button", { name: "Shorten URL" }));
    await screen.findByRole("button", { name: "Shorten URL" });
    expect(screen.queryByText(/campaign tags added/)).not.toBeInTheDocument();
  });

  it("survives a lone surrogate typed into a tag field", async () => {
    const { u } = await open(ada);
    await u.type(screen.getByLabelText("Long URL"), "https://example.com/");
    await u.click(screen.getByRole("button", { name: "Campaign tags" }));
    await u.click(screen.getByLabelText(/Source/));
    await u.paste("a\ud800b");
    expect(screen.getByText(/Will shorten:/)).toHaveTextContent("utm_source=a%EF%BF%BDb");
  });

  it("is keyboard friendly: the toggle reports its state and every field has a label", async () => {
    const { u } = await open(ada);
    const toggle = screen.getByRole("button", { name: "Campaign tags" });
    expect(toggle).toHaveAttribute("aria-expanded", "false");
    toggle.focus();
    await u.keyboard("{Enter}");
    expect(toggle).toHaveAttribute("aria-expanded", "true");
    for (const name of [/Source/, /Medium/, /Campaign \(/, /Term/, /Content/]) expect(screen.getByLabelText(name)).toBeInTheDocument();
  });
});
