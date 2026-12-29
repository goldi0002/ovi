import { render, screen, within } from "@testing-library/react";
import userEvent from "@testing-library/user-event";
import { App } from "@/App";
import { fakeApi } from "../support/fakeApi";

const LONG = "https://example.com/blog/2026/12/a-long-address-nobody-wants-to-type?ref=mail";

async function renderHome() {
  window.history.replaceState(null, "", "/");
  fakeApi();
  const view = render(<App />);
  await screen.findByRole("heading", { level: 1 });
  return view;
}

describe("Landing page", () => {
  it("shows a sample long and short URL until one is typed, then the visitor's own", async () => {
    const { container } = await renderHome();
    expect(screen.getByText(/\/winter-tickets$/)).toBeInTheDocument();

    const box = screen.getByLabelText("Long URL");
    await userEvent.type(box, LONG);
    expect(screen.getByText(LONG)).toBeInTheDocument();
    const short = `${window.location.host}/•••••••`;
    expect(screen.getByText(short)).toBeInTheDocument();
    expect(screen.getByText(`${short.length} characters instead of ${LONG.length}`)).toBeInTheDocument();

    await userEvent.clear(box);
    expect(screen.getByText(/\/winter-tickets$/)).toBeInTheDocument();
    expect(container.querySelector("h1")).toHaveTextContent("Make any link short enough to share.");
  });

  it("keeps the long URL inside the page, on two lines at most", async () => {
    await renderHome();
    const long = screen.getByText(/^https:\/\/www\.northfieldmuseum\.org/);
    expect(long).toHaveClass("line-clamp-2", "break-all");
    expect(long).not.toHaveClass("whitespace-nowrap");
  });

  it("doesn't claim a saving when the URL is already short", async () => {
    await renderHome();
    await userEvent.type(screen.getByLabelText("Long URL"), "https://a.co");
    expect(screen.getByText("https://a.co")).toBeInTheDocument();
    expect(screen.queryByText(/characters instead of/)).not.toBeInTheDocument();
  });

  it("hides the pictures from screen readers", async () => {
    await renderHome();
    expect(screen.getByText(/\/winter-tickets$/).closest("[aria-hidden=true]")).not.toBeNull();
    expect(screen.getByText("Expires 31 December").closest("[aria-hidden=true]")).not.toBeNull();
  });

  it("links to the guides from the top bar", async () => {
    await renderHome();
    const guides = within(within(screen.getByRole("banner")).getByRole("navigation", { name: "Guides" }));
    expect(guides.getAllByRole("link").map((a) => a.getAttribute("href"))).toEqual(["/qr-code-generator", "/url-shortener-api", "/self-host"]);
  });

  it("puts the link options after the URL box, so the main action comes first", async () => {
    await renderHome();
    const submit = screen.getByRole("button", { name: "Shorten URL" });
    const options = screen.getByRole("button", { name: "Campaign tags" });
    expect(submit.compareDocumentPosition(options) & Node.DOCUMENT_POSITION_FOLLOWING).toBeTruthy();
  });
});
