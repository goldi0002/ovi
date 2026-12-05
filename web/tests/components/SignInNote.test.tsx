import { render, screen } from "@testing-library/react";
import userEvent from "@testing-library/user-event";
import { afterEach, beforeEach, describe, expect, it, vi } from "vitest";
import { SignInNote } from "@/components/SignInNote";

beforeEach(() => localStorage.clear());
afterEach(() => vi.restoreAllMocks());

describe("SignInNote", () => {
  it("lists what an account adds, using the anonymous expiry", () => {
    render(<SignInNote anonymousLinkDays={30} onLogIn={() => {}} />);
    const note = screen.getByRole("region", { name: "Sign in benefits" });
    expect(note).toHaveTextContent("Choose your own custom codes");
    expect(note).toHaveTextContent("Anonymous links expire after 30 days.");
    expect(note).toHaveTextContent("See click stats for every link");
  });

  it("says '1 day' in the singular", () => {
    render(<SignInNote anonymousLinkDays={1} onLogIn={() => {}} />);
    expect(screen.getByText(/expire after 1 day\./)).toBeInTheDocument();
  });

  it("opens sign-in from its button", async () => {
    const onLogIn = vi.fn();
    render(<SignInNote anonymousLinkDays={30} onLogIn={onLogIn} />);
    await userEvent.click(screen.getByRole("button", { name: "Sign in" }));
    expect(onLogIn).toHaveBeenCalledOnce();
  });

  it("remembers 'Not now' in localStorage and stays hidden next time", async () => {
    const { unmount } = render(<SignInNote anonymousLinkDays={30} onLogIn={() => {}} />);
    await userEvent.click(screen.getByRole("button", { name: "Not now" }));
    expect(screen.queryByRole("region", { name: "Sign in benefits" })).not.toBeInTheDocument();
    expect(localStorage.getItem("ovi.signInNoteDismissed")).toBe("1");
    unmount();
    render(<SignInNote anonymousLinkDays={30} onLogIn={() => {}} />);
    expect(screen.queryByRole("region", { name: "Sign in benefits" })).not.toBeInTheDocument();
  });

  it("still works when storage is unavailable", async () => {
    vi.spyOn(Storage.prototype, "getItem").mockImplementation(() => {
      throw new Error("blocked");
    });
    vi.spyOn(Storage.prototype, "setItem").mockImplementation(() => {
      throw new Error("blocked");
    });
    render(<SignInNote anonymousLinkDays={30} onLogIn={() => {}} />);
    await userEvent.click(screen.getByRole("button", { name: "Not now" }));
    expect(screen.queryByRole("region", { name: "Sign in benefits" })).not.toBeInTheDocument();
  });
});
