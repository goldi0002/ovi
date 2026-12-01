import { CalendarDays, ChartColumn, Link2, LogIn, MousePointerClick } from "lucide-react";
import { useCallback, useEffect, useState } from "react";
import { ApiError, type OviApi, type Profile } from "../api";
import { AccountDataCard } from "../components/AccountDataCard";
import { ApiKeysCard } from "../components/ApiKeysCard";
import { BioCard } from "../components/BioCard";
import { GitHubIcon, GoogleIcon } from "../components/ProviderIcons";
import { Avatar, Badge, EmptyState, PageHeader, Skeleton, StatTile } from "../components/ui/primitives";
import { formatDateTime, formatRelative } from "../format";
import { useToast } from "../components/ui/Toast";
import { AppLink, navigate, PAGES } from "../router";
import { button, card, container, errorBox } from "../ui";
import { SignedOutPanel, usePageTitle } from "./common";

const numbers = new Intl.NumberFormat();

interface Props {
  api: OviApi;
  state: "loading" | "signedIn" | "signedOut";
  /** False for the admin API key, which has no account behind it. */
  hasProfile: boolean;
  onLogIn: () => void;
  onUnauthorized: () => void;
}

/** Who you are and a few totals for your links. Names and emails come from Google or GitHub, so there is nothing to edit. */
export function ProfilePage({ api, state, hasProfile, onLogIn, onUnauthorized }: Props) {
  usePageTitle("Profile");
  return (
    <main className={`${container} flex-1 py-8 sm:py-10`}>
      <PageHeader title="Profile" description="Your account and a summary of your links." />
      {state === "loading" ? null : state !== "signedIn" ? (
        <SignedOutPanel title="Sign in to see your profile" onLogIn={onLogIn} />
      ) : hasProfile ? (
        <ProfileView api={api} onUnauthorized={onUnauthorized} />
      ) : (
        <EmptyState
          icon={<LogIn />}
          heading
          title="The API key has no profile"
          description="You're signed in as the administrator with the server's API key. Sign in with Google or GitHub to have an account of your own."
        />
      )}
    </main>
  );
}

function ProfileView({ api, onUnauthorized }: { api: OviApi; onUnauthorized: () => void }) {
  const [profile, setProfile] = useState<Profile | null>(null);
  const [error, setError] = useState<string | null>(null);
  const notify = useToast();

  // The server has already ended the session; leave the page and let the app notice it is signed out.
  const onDeleted = useCallback(() => {
    navigate(PAGES.home);
    onUnauthorized();
    notify("Your account was deleted");
  }, [onUnauthorized, notify]);

  useEffect(() => {
    let current = true;
    api
      .profile()
      .then((p) => current && setProfile(p))
      .catch((err) => {
        if (!current) return;
        if (err instanceof ApiError && err.status === 401) onUnauthorized();
        else setError(err instanceof ApiError ? err.message : "Couldn't load your profile.");
      });
    return () => {
      current = false;
    };
  }, [api, onUnauthorized]);

  if (error) return <p className={errorBox} role="alert">{error}</p>;

  const loading = profile === null;
  const provider = profile?.provider === "google" ? "Google" : "GitHub";

  return (
    <div className="grid gap-6">
      <section className={`${card} flex flex-wrap items-center gap-4 p-5 sm:p-6`} aria-label="Account">
        {loading ? (
          <>
            <Skeleton className="size-14 rounded-full" />
            <div className="grid gap-2">
              <Skeleton className="h-5 w-40" />
              <Skeleton className="h-4 w-56" />
            </div>
          </>
        ) : (
          <>
            <Avatar name={profile.name} className="size-14 text-lg" />
            <div className="min-w-[10rem] flex-1">
              <h2 className="flex flex-wrap items-center gap-2 text-lg font-semibold">
                <span className="break-words">{profile.name}</span>
                {profile.isAdmin && <Badge tone="accent">Admin</Badge>}
              </h2>
              <p className="break-all text-sm text-muted">{profile.email ?? "No email shared"}</p>
            </div>
            <span className="flex shrink-0 items-center gap-1.5 text-sm text-muted">
              {profile.provider === "google" ? <GoogleIcon /> : <GitHubIcon />}
              Signed in with {provider}
            </span>
          </>
        )}
      </section>

      <dl className="grid grid-cols-3 gap-4 max-sm:gap-2.5">
        <StatTile compact label="Links" icon={<Link2 />} loading={loading} value={numbers.format(profile?.links ?? 0)} />
        <StatTile compact label="Active links" icon={<ChartColumn />} loading={loading} value={numbers.format(profile?.activeLinks ?? 0)} note="Not expired" />
        <StatTile compact label="Total clicks" icon={<MousePointerClick />} loading={loading} value={numbers.format(profile?.totalClicks ?? 0)} />
      </dl>

      <section className={`${card} grid gap-3 p-5 sm:p-6`} aria-label="Dates">
        <h2 className="flex items-center gap-2 text-sm font-semibold">
          <CalendarDays className="size-4 text-muted" aria-hidden="true" />
          Dates
        </h2>
        {loading ? (
          <Skeleton className="h-10 w-64" />
        ) : (
          <dl className="grid gap-1 text-sm">
            <div className="flex flex-wrap gap-x-2">
              <dt className="text-muted">Member since</dt>
              <dd>
                <time dateTime={profile.createdAt}>{formatDateTime(profile.createdAt)}</time>
              </dd>
            </div>
            <div className="flex flex-wrap gap-x-2">
              <dt className="text-muted">Last signed in</dt>
              <dd>
                <time dateTime={profile.lastLoginAt}>{formatRelative(profile.lastLoginAt)}</time>
              </dd>
            </div>
          </dl>
        )}
        <p className="text-xs text-muted">Your name and email come from {loading ? "your sign-in provider" : provider}. Change them there and they update the next time you sign in.</p>
      </section>

      <BioCard api={api} onUnauthorized={onUnauthorized} />

      <ApiKeysCard api={api} onUnauthorized={onUnauthorized} />

      <AccountDataCard api={api} onDeleted={onDeleted} onUnauthorized={onUnauthorized} />

      <div className="flex flex-wrap gap-2">
        <AppLink href={PAGES.links} className={button("default", "md", "max-sm:w-full")}>
          <Link2 />
          My Links
        </AppLink>
        <AppLink href={PAGES.analytics} className={button("default", "md", "max-sm:w-full")}>
          <ChartColumn />
          Analytics
        </AppLink>
      </div>
    </div>
  );
}
