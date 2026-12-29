import { ArrowUpRight } from "lucide-react";
import { useEffect, useState } from "react";
import type { OviApi, PublicBioPage } from "../api";
import { EmptyState, Skeleton } from "../components/ui/primitives";
import { AppLink, PAGES } from "../router";
import { button, focusRing } from "../ui";
import { usePageTitle } from "./common";

/** A link-in-bio page, as a visitor sees it. Every button goes through Ovi (/b/handle/id), which counts the click. */
export function BioPublicPage({ api, handle }: { api: OviApi; handle: string }) {
  const [page, setPage] = useState<PublicBioPage | "missing" | "failed" | null>(null);
  const [attempt, setAttempt] = useState(0);

  useEffect(() => {
    let current = true;
    setPage(null);
    api
      .publicBio(handle)
      .then((p) => current && setPage(p))
      .catch((err: { status?: number }) => current && setPage(err.status === 404 ? "missing" : "failed"));
    return () => {
      current = false;
    };
  }, [api, handle, attempt]);

  usePageTitle(page === "missing" ? "No page here" : typeof page === "object" && page ? page.title : null);

  if (page === "missing" || page === "failed")
    return (
      <main className="mx-auto w-full max-w-lg flex-1 px-4 py-16">
        <EmptyState
          heading="h1"
          title={page === "missing" ? "No page here" : "Couldn't load this page"}
          description={page === "missing" ? "This address has no page. It may have been removed, or the address has a typo." : "Check your connection and try again."}
          action={
            page === "missing" ? (
              <AppLink href={PAGES.home} className={button("primary", "md")}>
                Make a short link
              </AppLink>
            ) : (
              <button type="button" className={button("primary", "md")} onClick={() => setAttempt((n) => n + 1)}>
                Try again
              </button>
            )
          }
        />
      </main>
    );

  return (
    <main className="mx-auto grid w-full max-w-lg flex-1 content-start gap-6 px-4 py-10 sm:py-14">
      {page === null ? (
        <Skeleton className="h-48 w-full" />
      ) : (
        <>
          <header className="grid gap-2 text-center">
            <h1 className="text-[2rem] leading-tight font-bold tracking-[-0.03em] text-balance font-stretch-[112%]">{page.title}</h1>
            {page.description && <p className="text-sm text-muted text-balance">{page.description}</p>}
          </header>
          <ul className="grid gap-3" aria-label="Links">
            {page.entries.map((entry) => (
              <li key={entry.id}>
                <a
                  href={`/b/${encodeURIComponent(page.handle)}/${entry.id}`}
                  rel="nofollow noopener"
                  className={`flex min-h-16 items-center justify-between gap-3 rounded-full bg-surface px-7 py-3 shadow-card transition-shadow hover:shadow-card-hover ${focusRing}`}
                >
                  <span className="min-w-0">
                    <span className="block truncate text-base font-semibold">{entry.label}</span>
                    <span className="block truncate text-xs text-muted">{entry.host}</span>
                  </span>
                  <ArrowUpRight className="size-4 shrink-0 text-muted" aria-hidden="true" />
                </a>
              </li>
            ))}
          </ul>
          <p className="text-center text-xs text-muted">
            Made with{" "}
            <AppLink href={PAGES.home} className={`rounded font-medium underline-offset-2 hover:underline ${focusRing}`}>
              Ovi
            </AppLink>
            , a link shortener that doesn't track people.
          </p>
        </>
      )}
    </main>
  );
}
