import { fireEvent, render, screen, waitFor, within } from "@testing-library/react";
import userEvent from "@testing-library/user-event";
import { describe, expect, it } from "vitest";
import { App } from "@/App";
import { isExpired, isUsedUp, OviApi } from "@/api";
import { LinksTable } from "@/components/LinksTable";
import { parseClickLimit, usesLeftText } from "@/format";
import { fakeApi, link } from "../support/fakeApi";

const ada = { name: "Ada Lovelace", email: "ada@example.com", provider: "google" as const, isAdmin: false };

describe("click limit helpers", () => {
  it("reads the box: empty is no limit, a whole number is sent as is, anything else is left for the server to refuse", () => {
    expect(parseClickLimit("")).toBeUndefined();
    expect(parseClickLimit("  ")).toBeUndefined();
    expect(parseClickLimit("1")).toBe(1);
    expect(parseClickLimit(" 25 ")).toBe(25);
    expect(parseClickLimit("0")).toBe(0);
    expect(parseClickLimit("1,000")).toBe(1000);
    expect(parseClickLimit("1 000")).toBe(1000);
    expect(parseClickLimit("1_000_000")).toBe(1_000_000);
    expect(parseClickLimit("1.5")).toBe(0);
    expect(parseClickLimit("abc")).toBe(0);
  });

  it("describes the uses left", () => {
    expect(usesLeftText(link())).toBeNull();
    expect(usesLeftText(link({ maxClicks: 10, usesLeft: 3 }))).toBe("3 of 10 uses left");
    expect(usesLeftText(link({ maxClicks: 1, usesLeft: 1 }))).toBe("1 of 1 use left");
    expect(usesLeftText(link({ maxClicks: 5, usesLeft: 0 }))).toBe("Used up");
  });

  it("treats a used-up link as expired", () => {
    expect(isUsedUp(link({ maxClicks: 1, usesLeft: 0 }))).toBe(true);
    expect(isExpired(link({ maxClicks: 1, usesLeft: 0 }))).toBe(true);
    expect(isExpired(link({ maxClicks: 2, usesLeft: 1 }))).toBe(false);
    expect(isUsedUp(link())).toBe(false);
  });
});

describe("click limit on the create card", () => {
  async function open(user: typeof ada | null) {
    const api = fakeApi({ user });
    window.history.replaceState(null, "", "/");
    render(<App />);
    await screen.findByLabelText("Long URL");
    const u = userEvent.setup();
    await u.click(screen.getByRole("button", { name: "Code, expiry, click limit, password and tags" }));
    return { ...api, u };
  }

  it("sends maxClicks for a signed-in user and says so on the result", async () => {
    const { fetchMock, u } = await open(ada);
    await u.type(screen.getByLabelText("Long URL"), "https://example.com/invite");
    const limit = screen.getByLabelText(/Click limit/);
    expect(limit).toHaveAccessibleDescription(/1 makes a one-time link/);
    await u.type(limit, "1");
    await u.click(screen.getByRole("button", { name: "Shorten URL" }));

    const result = await screen.findByRole("region", { name: "New short link" });
    expect(within(result).getByText("One-time link: it opens once.")).toBeInTheDocument();
    const post = fetchMock.mock.calls.find(([u2, init]) => init?.method === "POST" && String(u2) === "/api/links")!;
    expect(JSON.parse(String(post[1]!.body)).maxClicks).toBe(1);
    expect(screen.getByLabelText(/Click limit/)).toHaveValue("");
  });

  it("leaves maxClicks out when the box is empty", async () => {
    const { fetchMock, u } = await open(ada);
    await u.type(screen.getByLabelText("Long URL"), "https://example.com/");
    await u.click(screen.getByRole("button", { name: "Shorten URL" }));
    await screen.findByRole("region", { name: "New short link" });
    const post = fetchMock.mock.calls.find(([u2, init]) => init?.method === "POST" && String(u2) === "/api/links")!;
    expect(JSON.parse(String(post[1]!.body))).not.toHaveProperty("maxClicks");
  });

  it("is turned off without an account, and says why", async () => {
    await open(null);
    const limit = screen.getByLabelText(/Click limit/);
    expect(limit).toBeDisabled();
    expect(limit).toHaveAccessibleDescription("Sign in to limit how many times a link opens.");
  });
});

describe("click limit in the links list and edit dialog", () => {
  beforeEach(() => window.history.replaceState(null, "", "/links"));

  async function renderTable() {
    const user = userEvent.setup();
    render(<LinksTable api={new OviApi("good-key")} onUnauthorized={() => {}} />);
    await screen.findByRole("table");
    return user;
  }

  it("shows the uses left, and Used up once they are gone", async () => {
    fakeApi({
      links: [link({ code: "some", maxClicks: 10, usesLeft: 3 }), link({ code: "gone", maxClicks: 1, usesLeft: 0 }), link({ code: "free" })],
    });
    await renderTable();
    const table = screen.getByRole("table");
    expect(within(table).getByText("3 of 10 uses left")).toBeInTheDocument();
    expect(within(table).getByText("Used up")).toBeInTheDocument();
    expect(within(table).getAllByText("Active")).toHaveLength(2);
  });

  it("sets a limit from the edit dialog", async () => {
    const { fetchMock } = fakeApi({ links: [link({ code: "docs" })] });
    const user = await renderTable();
    await user.click(screen.getByRole("button", { name: "Edit /docs" }));
    const dialog = screen.getByRole("dialog", { name: "Edit /docs" });
    await user.type(within(dialog).getByLabelText(/Click limit/), "5");
    await user.click(within(dialog).getByRole("button", { name: "Save" }));

    expect(await within(screen.getByRole("table")).findByText("5 of 5 uses left")).toBeInTheDocument();
    const patch = fetchMock.mock.calls.find(([, init]) => init?.method === "PATCH")!;
    expect(JSON.parse(String(patch[1]!.body))).toEqual({ maxClicks: 5 });
  });

  it("removes a limit with clearMaxClicks when the box is emptied", async () => {
    const { fetchMock } = fakeApi({ links: [link({ code: "once", maxClicks: 1, usesLeft: 0 })] });
    const user = await renderTable();
    await user.click(screen.getByRole("button", { name: "Edit /once" }));
    const dialog = screen.getByRole("dialog", { name: "Edit /once" });
    const box = within(dialog).getByLabelText(/Click limit/);
    expect(box).toHaveValue("1");
    expect(box).toHaveAccessibleDescription(/Used up\. Uses already made count toward a new limit/);
    await user.clear(box);
    await user.click(within(dialog).getByRole("button", { name: "Save" }));

    expect(await within(screen.getByRole("table")).findByText("Active")).toBeInTheDocument();
    const patch = fetchMock.mock.calls.find(([, init]) => init?.method === "PATCH")!;
    expect(JSON.parse(String(patch[1]!.body))).toEqual({ clearMaxClicks: true });
  });

  it("never removes a limit because of a badly typed number", async () => {
    const { fetchMock } = fakeApi({ links: [link({ code: "once", maxClicks: 1, usesLeft: 0 })] });
    const user = await renderTable();
    await user.click(screen.getByRole("button", { name: "Edit /once" }));
    const dialog = screen.getByRole("dialog", { name: "Edit /once" });
    const box = within(dialog).getByLabelText(/Click limit/);
    await user.clear(box);
    await user.type(box, "ten");
    expect(box).toHaveValue("ten");
    await user.click(within(dialog).getByRole("button", { name: "Save" }));

    await waitFor(() => expect(box).toHaveAttribute("aria-invalid", "true"));
    expect(box).toHaveAccessibleDescription("The click limit must be a whole number from 1 to 1,000,000.");
    const patch = fetchMock.mock.calls.find(([, init]) => init?.method === "PATCH")!;
    expect(JSON.parse(String(patch[1]!.body))).toEqual({ maxClicks: 0 });
    expect(within(screen.getByRole("table")).getByText("Used up")).toBeInTheDocument();
  });

  it("shows the API's error next to the limit", async () => {
    fakeApi({ links: [link({ code: "docs" })] });
    const user = await renderTable();
    await user.click(screen.getByRole("button", { name: "Edit /docs" }));
    const dialog = screen.getByRole("dialog", { name: "Edit /docs" });
    const box = within(dialog).getByLabelText(/Click limit/);
    fireEvent.change(box, { target: { value: "2000000" } });
    await user.click(within(dialog).getByRole("button", { name: "Save" }));

    await waitFor(() => expect(box).toHaveAttribute("aria-invalid", "true"));
    expect(box).toHaveAccessibleDescription("The click limit must be a whole number from 1 to 1,000,000.");
  });
});
