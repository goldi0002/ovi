/** Codes Ovi makes up are this long (CodeGenerator); dots stand in for one until the link exists. */
const CODE_PLACEHOLDER = "•".repeat(7);
const SAMPLE_CODE = "winter-tickets";
const SAMPLE_URL =
  "https://www.northfieldmuseum.org/exhibitions/2026/winter-light/late-openings/tickets?ref=newsletter&utm_source=email&utm_medium=newsletter&utm_campaign=opening-week&utm_content=hero-button&session=7f3a91c2e8b04d65&lang=en-GB";

/**
 * The hero's picture of what Ovi does: the long URL runs off the edge of the screen, the short one fits. It shows a
 * sample until someone pastes their own link, then that. Decoration only (the heading says the same), so it is hidden
 * from screen readers. Its section must clip the overflow.
 */
export function UrlRunway({ url }: { url: string }) {
  const typed = url.trim();
  const long = typed || SAMPLE_URL;
  const short = `${window.location.host}/${typed ? CODE_PLACEHOLDER : SAMPLE_CODE}`;
  return (
    <div aria-hidden="true" className="text-[clamp(1.125rem,2.5vw,2rem)] leading-tight font-medium tracking-[-0.015em]">
      <p className="w-max animate-run-out whitespace-nowrap text-muted">{long}</p>
      <div className="mt-1.5 flex animate-land flex-wrap items-baseline gap-x-4 sm:mt-2.5">
        <p className="font-semibold text-hero-cyan">{short}</p>
        {long.length > short.length && (
          <p className="text-sm font-normal tracking-normal text-muted sm:text-base">
            {short.length} characters instead of {long.length}
          </p>
        )}
      </div>
    </div>
  );
}
