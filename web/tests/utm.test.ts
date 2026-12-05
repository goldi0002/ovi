import { describe, expect, it } from "vitest";
import { EMPTY_UTM, hasUtm, withUtm, type UtmValues } from "@/utm";

const tags = (over: Partial<UtmValues>): UtmValues => ({ ...EMPTY_UTM, ...over });

describe("withUtm", () => {
  it("returns the URL unchanged when no tag is filled in", () => {
    expect(withUtm("https://example.com/a?x=1#top", EMPTY_UTM)).toBe("https://example.com/a?x=1#top");
    expect(withUtm("https://example.com", tags({ utm_source: "   " }))).toBe("https://example.com");
  });

  it("adds a query string to a URL that has none", () => {
    expect(withUtm("https://example.com/page", tags({ utm_source: "news", utm_medium: "email" }))).toBe(
      "https://example.com/page?utm_source=news&utm_medium=email",
    );
  });

  it("keeps the existing query string exactly as it was and appends after it", () => {
    expect(withUtm("https://example.com/p?a=1&b=x%20y&c=a+b", tags({ utm_campaign: "spring" }))).toBe(
      "https://example.com/p?a=1&b=x%20y&c=a+b&utm_campaign=spring",
    );
  });

  it("keeps the #fragment at the end", () => {
    expect(withUtm("https://example.com/p#pricing", tags({ utm_source: "x" }))).toBe("https://example.com/p?utm_source=x#pricing");
    expect(withUtm("https://example.com/p?a=1#pricing", tags({ utm_source: "x" }))).toBe("https://example.com/p?a=1&utm_source=x#pricing");
  });

  it("replaces a tag that is already there instead of duplicating it", () => {
    expect(withUtm("https://example.com/?utm_source=old&a=1&UTM_MEDIUM=m", tags({ utm_source: "new", utm_medium: "email" }))).toBe(
      "https://example.com/?a=1&utm_source=new&utm_medium=email",
    );
  });

  it("leaves tags that aren't being set alone", () => {
    expect(withUtm("https://example.com/?utm_term=keep", tags({ utm_source: "x" }))).toBe("https://example.com/?utm_term=keep&utm_source=x");
  });

  it("encodes values, including spaces, ampersands, equals signs and non-ASCII text", () => {
    expect(withUtm("https://example.com", tags({ utm_term: "running shoes & socks=1", utm_content: "café" }))).toBe(
      "https://example.com?utm_term=running%20shoes%20%26%20socks%3D1&utm_content=caf%C3%A9",
    );
  });

  it("copes with a lone surrogate instead of throwing", () => {
    expect(withUtm("https://example.com/", tags({ utm_term: "a\ud800b" }))).toBe("https://example.com/?utm_term=a%EF%BF%BDb");
    expect(withUtm("https://example.com/", tags({ utm_term: "ok 😀" }))).toBe("https://example.com/?utm_term=ok%20%F0%9F%98%80");
  });

  it("replaces keys written in capitals or percent-encoded, and every duplicate", () => {
    expect(withUtm("https://example.com/?UTM_Source=a&utm%5Fsource=b&utm_source=c&k=v", tags({ utm_source: "new" }))).toBe(
      "https://example.com/?k=v&utm_source=new",
    );
  });

  it("trims the values and the URL", () => {
    expect(withUtm("  https://example.com/a  ", tags({ utm_source: "  news " }))).toBe("https://example.com/a?utm_source=news");
  });

  it("handles a trailing ? or & without leaving an empty parameter", () => {
    expect(withUtm("https://example.com/a?", tags({ utm_source: "x" }))).toBe("https://example.com/a?utm_source=x");
    expect(withUtm("https://example.com/a?b=1&", tags({ utm_source: "x" }))).toBe("https://example.com/a?b=1&utm_source=x");
  });

  it("doesn't touch something that isn't an http(s) URL", () => {
    expect(withUtm("javascript:alert(1)", tags({ utm_source: "x" }))).toBe("javascript:alert(1)");
    expect(withUtm("not a url", tags({ utm_source: "x" }))).toBe("not a url");
    expect(withUtm("ftp://example.com/f", tags({ utm_source: "x" }))).toBe("ftp://example.com/f");
  });
});

describe("hasUtm", () => {
  it("is true only when a tag has text", () => {
    expect(hasUtm(EMPTY_UTM)).toBe(false);
    expect(hasUtm(tags({ utm_term: "  " }))).toBe(false);
    expect(hasUtm(tags({ utm_term: "x" }))).toBe(true);
  });
});
