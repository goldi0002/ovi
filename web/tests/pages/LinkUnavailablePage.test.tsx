import { render, screen } from "@testing-library/react";
import { App } from "@/App";

function setState(value: string | null) {
  document.head.querySelectorAll('meta[name="ovi-link-state"]').forEach((m) => m.remove());
  if (value === null) return;
  const meta = document.createElement("meta");
  meta.name = "ovi-link-state";
  meta.content = value;
  document.head.appendChild(meta);
}

afterEach(() => setState(null));

describe("LinkUnavailablePage", () => {
  it.each([
    ["not-found", "We couldn't find that link", "Check the address for typos, or ask whoever sent it."],
    ["expired", "This link has expired", "It was only set up to work until a certain date."],
    ["disabled", "This link isn't available", "It has been turned off."],
  ])("renders the %s state at any path", (state, title, body) => {
    window.history.replaceState(null, "", "/links");
    setState(state);
    render(<App />);
    const h1 = screen.getByRole("heading", { level: 1, name: title });
    expect(screen.getAllByRole("heading", { level: 1 })).toHaveLength(1);
    expect(screen.getByText(body)).toBeInTheDocument();
    expect(h1).toHaveFocus();
    expect(document.title).toContain(title);
    expect(screen.getByRole("link", { name: "Create your own short link" })).toHaveAttribute("href", "/");
    expect(screen.getByRole("link", { name: "Ovi home" })).toHaveAttribute("href", "/");
    expect(screen.queryByRole("link", { name: /report/i })).toBeNull();
    expect(screen.queryByRole("banner")).toBeNull();
  });

  it("does not echo the path into the page", () => {
    window.history.replaceState(null, "", "/secretcode9?x=leak");
    setState("not-found");
    const { container } = render(<App />);
    expect(container.textContent).not.toMatch(/secretcode9|leak/);
  });

  it.each(["", "bogus", "EXPIRED"])("ignores unknown value %j", (value) => {
    window.history.replaceState(null, "", "/privacy");
    setState(value);
    render(<App />);
    expect(screen.queryByRole("link", { name: "Create your own short link" })).toBeNull();
  });
});
