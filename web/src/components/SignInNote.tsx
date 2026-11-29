import { Check } from "lucide-react";
import { useState, type ReactNode } from "react";
import { loadSignInNoteDismissed, saveSignInNoteDismissed } from "../storage";
import { button, card } from "../ui";

/**
 * Shown to a signed-out visitor under their new link: what an account adds. Closing it is remembered
 * on this device (localStorage only), so it never nags.
 */
export function SignInNote({ anonymousLinkDays, onLogIn }: { anonymousLinkDays: number; onLogIn: () => void }) {
  const [dismissed, setDismissed] = useState(loadSignInNoteDismissed);
  if (dismissed) return null;

  return (
    <section className={`${card} grid gap-3 p-4 sm:p-5`} aria-label="Sign in benefits">
      <h2 className="text-sm font-semibold">Get more from your links</h2>
      <ul className="grid gap-1.5 text-[0.8125rem] text-muted">
        <Perk>Choose your own custom codes</Perk>
        <Perk>
          Links that never expire. Anonymous links expire after {anonymousLinkDays} {anonymousLinkDays === 1 ? "day" : "days"}.
        </Perk>
        <Perk>See click stats for every link</Perk>
      </ul>
      <div className="flex flex-wrap gap-2">
        <button type="button" className={button("primary", "md")} onClick={onLogIn}>
          Sign in
        </button>
        <button
          type="button"
          className={button("ghost", "md")}
          onClick={() => {
            saveSignInNoteDismissed();
            setDismissed(true);
          }}
        >
          Not now
        </button>
      </div>
    </section>
  );
}

function Perk({ children }: { children: ReactNode }) {
  return (
    <li className="flex items-start gap-2">
      <Check className="mt-0.5 size-3.5 shrink-0 text-success" aria-hidden="true" />
      <span>{children}</span>
    </li>
  );
}
