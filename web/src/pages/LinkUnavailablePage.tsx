import { LinkIcon } from "lucide-react";
import { useEffect, useRef } from "react";
import { Brand } from "../components/Header";
import { button, card, container, focusRing, pageTitle } from "../ui";
import { usePageTitle } from "./common";

export type LinkState = "not-found" | "expired" | "disabled";

const COPY: Record<LinkState, { title: string; body: string }> = {
  "not-found": { title: "We couldn't find that link", body: "Check the address for typos, or ask whoever sent it." },
  expired: { title: "This link has expired", body: "It was only set up to work until a certain date." },
  disabled: { title: "This link isn't available", body: "It has been turned off." },
};

/** The state the server announced for a dead short link, or null for anything else. */
export function readLinkState(): LinkState | null {
  const value = document.querySelector('meta[name="ovi-link-state"]')?.getAttribute("content");
  return value === "not-found" || value === "expired" || value === "disabled" ? value : null;
}

/** Shown instead of the app when a short link is dead. Uses only the state, never the code or URL. */
export function LinkUnavailablePage({ state }: { state: LinkState }) {
  const { title, body } = COPY[state];
  const heading = useRef<HTMLHeadingElement>(null);
  usePageTitle(title);
  useEffect(() => heading.current?.focus(), []);

  return (
    <main className={`${container} grid min-h-dvh flex-1 place-items-center py-8 sm:py-10`}>
      <div className="grid w-full max-w-xl justify-items-center gap-6">
        {/* Plain links: this page replaces the app, so its router isn't running. */}
        <a href="/" aria-label="Ovi home" className={`rounded-full ${focusRing}`}>
          <Brand />
        </a>
        <div className={`${card} grid w-full max-w-xl justify-items-center gap-2 px-6 py-12 text-center`}>
          <span className="mb-2 grid size-12 place-items-center rounded-full bg-accent-soft text-accent-text [&_svg]:size-5" aria-hidden="true">
            <LinkIcon />
          </span>
          <h1 ref={heading} tabIndex={-1} className={`${pageTitle} outline-none`}>
            {title}
          </h1>
          <p className="text-sm text-muted">{body}</p>
          <div className="mt-4 flex flex-wrap justify-center gap-2">
            <a href="/" className={button("primary", "lg")}>
              Create your own short link
            </a>
          </div>
        </div>
      </div>
    </main>
  );
}
