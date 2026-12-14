import { render, screen, waitFor, within } from "@testing-library/react";
import userEvent from "@testing-library/user-event";
import { afterEach, describe, expect, it } from "vitest";
import { App } from "@/App";
import { OviApi } from "@/api";
import { EditLinkDialog } from "@/components/EditLinkDialog";
import { LinksTable } from "@/components/LinksTable";
import { addTags, normalizeTag, sameTags, TAG_LIMITS } from "@/tags";
import { fakeApi, link } from "../support/fakeApi";

const ada = { name: "Ada Lovelace", email: "ada@example.com", provider: "google" as const, isAdmin: false };

/** Every /api/links list request, as URLs. */
function listCalls(fetchMock: ReturnType<typeof fakeApi>["fetchMock"]) {
  return fetchMock.mock.calls
    .map(([u, init]) => ({ url: new URL(String(u), "http://localhost"), method: init?.method ?? "GET" }))
    .filter(({ url, method }) => method === "GET" && url.pathname === "/api/links");
}

const rowCodes = () =>
  within(screen.getByRole("table"))
    .getAllByRole("link", { name: /^\// })
    .map((a) => a.textContent);

async function renderTable(path = "/links") {
  window.history.replaceState(null, "", path);
  const user = userEvent.setup();
  render(<LinksTable api={new OviApi()} onUnauthorized={() => {}} />);
  await screen.findByRole("table");
  return user;
}

const tagged = () => [
  link({ code: "docs", url: "https://docs.example.com", tags: ["docs", "work"] }),
  link({ code: "shop", url: "https://shop.example.com", tags: ["work"] }),
  link({ code: "home", url: "https://home.example.com" }),
];

describe("tag rules", () => {
  it("trims and lowercases, and refuses what the server refuses", () => {
    expect(normalizeTag("  Work ")).toBe("work");
    expect(normalizeTag("q4-launch_2026")).toBe("q4-launch_2026");
    expect(normalizeTag("")).toBeNull();
    expect(normalizeTag("two words")).toBeNull();
    expect(normalizeTag("café")).toBeNull();
    expect(normalizeTag("Kelvin")).toBeNull();
    expect(normalizeTag("a".repeat(TAG_LIMITS.length))).toBe("a".repeat(TAG_LIMITS.length));
    expect(normalizeTag("a".repeat(TAG_LIMITS.length + 1))).toBeNull();
  });

  it("adds several at once, sorted and without repeats, up to the limit", () => {
    expect(addTags(["work"], "Launch, WORK docs")).toEqual({ tags: ["docs", "launch", "work"], error: null });
    const ten = Array.from({ length: TAG_LIMITS.count }, (_, i) => `t${i}`);
    expect(addTags(ten, "t1")).toEqual({ tags: [...ten].sort(), error: null });
    expect(addTags(ten, "eleven").error).toMatch(/at most 10 tags/);
    expect(addTags(["work"], "ok, no!").error).toMatch(/“no!” can't be a tag/);
    expect(addTags(["work"], "ok, no!").tags).toEqual(["work"]);
    expect(sameTags(["a", "b"], ["b", "a"])).toBe(true);
    expect(sameTags(["a"], ["a", "b"])).toBe(false);
  });
});

describe("tags on My Links", () => {
  it("shows each link's tags and a chip per tag with its count", async () => {
    fakeApi({ user: ada, links: tagged() });
    await renderTable();

    expect(within(screen.getByRole("list", { name: "Tags of /docs" })).getAllByRole("button").map((b) => b.textContent)).toEqual(["docs", "work"]);
    expect(screen.queryByRole("list", { name: "Tags of /home" })).not.toBeInTheDocument();
    const chips = within(await screen.findByRole("group", { name: "Filter by tag" })).getAllByRole("button");
    expect(chips.map((c) => c.textContent)).toEqual(["docs1", "work2"]);
    expect(chips.every((c) => c.getAttribute("aria-pressed") === "false")).toBe(true);
  });

  it("filters by a chip, keeps it in the address, and clears it on a second click", async () => {
    const { fetchMock } = fakeApi({ user: ada, links: tagged() });
    const user = await renderTable("/links?sort=clicks");
    const group = await screen.findByRole("group", { name: "Filter by tag" });

    await user.click(within(group).getByRole("button", { name: /^work/ }));
    await waitFor(() => expect(rowCodes()).toEqual(["/docs", "/shop"]));
    expect(listCalls(fetchMock).at(-1)!.url.searchParams.get("tag")).toBe("work");
    expect(window.location.search).toBe("?sort=clicks&tag=work");
    expect(within(group).getByRole("button", { name: /^work/ })).toHaveAttribute("aria-pressed", "true");

    await user.click(within(group).getByRole("button", { name: /^work/ }));
    await waitFor(() => expect(rowCodes()).toHaveLength(3));
    expect(listCalls(fetchMock).at(-1)!.url.searchParams.has("tag")).toBe(false);
    expect(window.location.search).toBe("?sort=clicks");
  });

  it("starts from the tag in the address, and a tag on a row filters too", async () => {
    const { fetchMock } = fakeApi({ user: ada, links: tagged() });
    const user = await renderTable("/links?tag=Docs");
    await waitFor(() => expect(rowCodes()).toEqual(["/docs"]));
    expect(listCalls(fetchMock)[0].url.searchParams.get("tag")).toBe("docs");

    await user.click(screen.getByRole("button", { name: "Show links tagged work" }));
    await waitFor(() => expect(rowCodes()).toEqual(["/docs", "/shop"]));
    expect(window.location.search).toBe("?tag=work");
  });

  it("ignores a tag in the address that can't be a tag", async () => {
    const { fetchMock } = fakeApi({ user: ada, links: tagged() });
    await renderTable("/links?tag=not%20a%20tag");
    expect(rowCodes()).toHaveLength(3);
    expect(listCalls(fetchMock)[0].url.searchParams.has("tag")).toBe(false);
  });

  it("says when no link has the tag, and clears it", async () => {
    fakeApi({ user: ada, links: tagged() });
    window.history.replaceState(null, "", "/links?tag=gone");
    const user = userEvent.setup();
    render(<LinksTable api={new OviApi()} onUnauthorized={() => {}} />);
    expect(await screen.findByText("No links tagged “gone”.")).toBeInTheDocument();
    // The chip for the current tag stays, so it can be turned off.
    expect(within(screen.getByRole("group", { name: "Filter by tag" })).getByRole("button", { name: "gone" })).toHaveAttribute("aria-pressed", "true");

    await user.click(screen.getByRole("button", { name: "Clear search and filter" }));
    await waitFor(() => expect(rowCodes()).toHaveLength(3));
    expect(window.location.search).toBe("");
  });

  it("shows no chips when there are no tags", async () => {
    fakeApi({ user: ada, links: [link({ code: "plain" })] });
    await renderTable();
    expect(screen.queryByRole("group", { name: "Filter by tag" })).not.toBeInTheDocument();
  });

  it("edits a link's tags and refreshes the chips", async () => {
    const { store, fetchMock } = fakeApi({ user: ada, links: tagged() });
    const user = await renderTable();
    await user.click(screen.getByRole("button", { name: "Edit /home" }));
    const dialog = screen.getByRole("dialog", { name: "Edit /home" });

    const box = within(dialog).getByRole("textbox", { name: /Tags/ });
    await user.type(box, "Family{Enter}");
    await user.type(box, "work,");
    expect(within(within(dialog).getByRole("list", { name: "Added tags" })).getAllByRole("listitem").map((li) => li.textContent)).toEqual([
      "family",
      "work",
    ]);
    await user.click(within(dialog).getByRole("button", { name: "Remove tag family" }));
    await user.click(within(dialog).getByRole("button", { name: "Save" }));

    await waitFor(() => expect(screen.queryByRole("dialog")).not.toBeInTheDocument());
    expect(store.find((l) => l.code === "home")!.tags).toEqual(["work"]);
    const patch = fetchMock.mock.calls.find(([, init]) => init?.method === "PATCH")!;
    expect(JSON.parse(String(patch[1]!.body))).toEqual({ tags: ["work"] });
    await waitFor(() =>
      expect(within(screen.getByRole("group", { name: "Filter by tag" })).getByRole("button", { name: /^work/ })).toHaveTextContent("work3"),
    );
  });
});

describe("the tag field", () => {
  it("says what's wrong with a tag and doesn't add it", async () => {
    fakeApi({ user: ada, links: [link({ code: "docs" })] });
    const user = userEvent.setup();
    render(<EditLinkDialog api={new OviApi()} link={link({ code: "docs" })} onClose={() => {}} onSaved={() => {}} onUnauthorized={() => {}} />);
    const box = screen.getByRole("textbox", { name: /Tags/ });
    await user.type(box, "no way!{Enter}");
    expect(screen.getByRole("alert")).toHaveTextContent("“way!” can't be a tag");
    expect(box).toHaveAttribute("aria-invalid", "true");
    expect(screen.queryByRole("list", { name: "Added tags" })).not.toBeInTheDocument();
  });

  it("removes the last tag with Backspace and sends only changed tags", async () => {
    const { fetchMock } = fakeApi({ user: ada, links: [link({ code: "docs", tags: ["a", "b"] })] });
    const user = userEvent.setup();
    render(<EditLinkDialog api={new OviApi()} link={link({ code: "docs", tags: ["a", "b"] })} onClose={() => {}} onSaved={() => {}} onUnauthorized={() => {}} />);
    await user.click(screen.getByRole("textbox", { name: /Tags/ }));
    await user.keyboard("{Backspace}");
    expect(screen.getAllByRole("button", { name: /^Remove tag/ }).map((b) => b.getAttribute("aria-label"))).toEqual(["Remove tag a"]);
    await user.click(screen.getByRole("button", { name: "Save" }));
    await waitFor(() => expect(fetchMock.mock.calls.some(([, init]) => init?.method === "PATCH")).toBe(true));
    const patch = fetchMock.mock.calls.find(([, init]) => init?.method === "PATCH")!;
    expect(JSON.parse(String(patch[1]!.body))).toEqual({ tags: ["a"] });
  });

  it("stays usable at the limit: it says so, keeps focus, and Backspace still removes a tag", async () => {
    fakeApi({ user: ada, links: [link({ code: "docs" })] });
    const user = userEvent.setup();
    const nine = Array.from({ length: TAG_LIMITS.count - 1 }, (_, i) => `t${i}`);
    render(<EditLinkDialog api={new OviApi()} link={link({ code: "docs", tags: nine })} onClose={() => {}} onSaved={() => {}} onUnauthorized={() => {}} />);
    const box = screen.getByRole("textbox", { name: /Tags/ });
    await user.type(box, "tenth{Enter}");
    expect(screen.getAllByRole("button", { name: /^Remove tag/ })).toHaveLength(TAG_LIMITS.count);
    expect(box).toBeEnabled();
    expect(box).toHaveFocus();

    await user.type(box, "eleventh{Enter}");
    expect(screen.getByRole("alert")).toHaveTextContent("at most 10 tags");
    await user.clear(box);
    await user.keyboard("{Backspace}");
    expect(screen.getAllByRole("button", { name: /^Remove tag/ })).toHaveLength(TAG_LIMITS.count - 1);
    expect(screen.queryByRole("button", { name: "Remove tag tenth" })).not.toBeInTheDocument();
  });

  it("keeps the dialog open when the typed text can't be a tag, instead of saving without it", async () => {
    const { fetchMock } = fakeApi({ user: ada, links: [link({ code: "docs" })] });
    const user = userEvent.setup();
    let saved = false;
    render(<EditLinkDialog api={new OviApi()} link={link({ code: "docs" })} onClose={() => {}} onSaved={() => (saved = true)} onUnauthorized={() => {}} />);
    const box = screen.getByRole("textbox", { name: /Tags/ });
    await user.type(box, "launch!");
    await user.click(screen.getByRole("button", { name: "Save" }));

    expect(screen.getByRole("alert")).toHaveTextContent("“launch!” can't be a tag");
    expect(box).toHaveFocus();
    expect(saved).toBe(false);
    expect(fetchMock.mock.calls.some(([, init]) => init?.method === "PATCH")).toBe(false);

    // Fixed, it saves.
    await user.clear(box);
    await user.type(box, "launch");
    await user.click(screen.getByRole("button", { name: "Save" }));
    await waitFor(() => expect(saved).toBe(true));
    const patch = fetchMock.mock.calls.find(([, init]) => init?.method === "PATCH")!;
    expect(JSON.parse(String(patch[1]!.body))).toEqual({ tags: ["launch"] });
  });

  it("isn't offered to the admin API key, which has no account to tag for", () => {
    fakeApi({ links: [link({ code: "docs" })] });
    render(<EditLinkDialog api={new OviApi("good-key")} link={link({ code: "docs" })} onClose={() => {}} onSaved={() => {}} onUnauthorized={() => {}} />);
    expect(screen.queryByRole("textbox", { name: /Tags/ })).not.toBeInTheDocument();
  });
});

describe("tags on the create card", () => {
  async function open(user: typeof ada | null) {
    const api = fakeApi({ user });
    window.history.replaceState(null, "", "/");
    render(<App />);
    await screen.findByLabelText("Long URL");
    return { ...api, u: userEvent.setup() };
  }

  it("sends the tags with a new link and clears them afterwards", async () => {
    const { store, fetchMock, u } = await open(ada);
    await u.type(screen.getByLabelText("Long URL"), "https://example.com/");
    await u.click(screen.getByRole("button", { name: "Code, expiry, click limit, password and tags" }));
    await u.type(screen.getByRole("textbox", { name: /Tags/ }), "Launch, work{Enter}");
    await u.click(screen.getByRole("button", { name: "Shorten URL" }));
    await screen.findByRole("region", { name: "New short link" });

    expect(store[0].tags).toEqual(["launch", "work"]);
    const post = fetchMock.mock.calls.find(([u2, init]) => init?.method === "POST" && String(u2).endsWith("/api/links"))!;
    expect(JSON.parse(String(post[1]!.body)).tags).toEqual(["launch", "work"]);
    expect(screen.queryByRole("list", { name: "Added tags" })).not.toBeInTheDocument();
  });

  afterEach(() => sessionStorage.clear());

  it("doesn't shorten without a typed tag that can't be added", async () => {
    const { fetchMock, u } = await open(ada);
    await u.type(screen.getByLabelText("Long URL"), "https://example.com/");
    await u.click(screen.getByRole("button", { name: "Code, expiry, click limit, password and tags" }));
    await u.type(screen.getByRole("textbox", { name: /Tags/ }), "no way!");
    await u.click(screen.getByRole("button", { name: "Shorten URL" }));

    expect(screen.getByText(/can't be a tag/)).toBeInTheDocument();
    expect(screen.getByRole("textbox", { name: /Tags/ })).toHaveFocus();
    expect(fetchMock.mock.calls.some(([u2, init]) => init?.method === "POST" && String(u2).endsWith("/api/links"))).toBe(false);
  });

  it("isn't offered to the admin API key, and no tags are sent", async () => {
    sessionStorage.setItem("ovi.apiKey", "good-key");
    const { fetchMock, u } = await open(null);
    await u.click(screen.getByRole("button", { name: "Code, expiry, click limit, password and tags" }));
    expect(screen.getByRole("textbox", { name: /Tags/ })).toBeDisabled();
    expect(screen.getByText("The admin key has no account to tag links for.")).toBeInTheDocument();
    // The custom code is still the admin's to choose.
    expect(screen.getByPlaceholderText("my-link")).toBeEnabled();

    await u.type(screen.getByLabelText("Long URL"), "https://example.com/");
    await u.click(screen.getByRole("button", { name: "Shorten URL" }));
    await screen.findByRole("region", { name: "New short link" });
    const post = fetchMock.mock.calls.find(([u2, init]) => init?.method === "POST" && String(u2).endsWith("/api/links"))!;
    expect(JSON.parse(String(post[1]!.body))).not.toHaveProperty("tags");
  });

  it("doesn't let anonymous visitors tag links", async () => {
    const { u } = await open(null);
    await u.click(screen.getByRole("button", { name: "Code, expiry, click limit, password and tags" }));
    expect(screen.getByRole("textbox", { name: /Tags/ })).toBeDisabled();
    expect(screen.getByText(/Sign in to tag your links/)).toBeInTheDocument();
  });
});
