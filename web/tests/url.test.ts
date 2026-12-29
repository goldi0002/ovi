import { completeUrl, looksLikeUrl } from "@/url";

describe("completeUrl", () => {
  it.each([
    ["example.com", "https://example.com"],
    ["  example.com/some/page?x=1#y ", "https://example.com/some/page?x=1#y"],
    ["www.example.co.uk", "https://www.example.co.uk"],
    ["example.com:8080/x", "https://example.com:8080/x"],
    ["//example.com/x", "https://example.com/x"],
    ["bücher.example/a", "https://bücher.example/a"],
    ["example.com/@ada", "https://example.com/@ada"],
  ])("adds https:// to %j", (typed, expected) => {
    expect(completeUrl(typed)).toBe(expected);
    expect(looksLikeUrl(typed)).toBe(true);
  });

  it.each(["https://example.com/a", "http://example.com", "HTTPS://EXAMPLE.COM", "ftp://example.com/f", "javascript:alert(1)", "mailto:ada@example.com"])(
    "leaves %j alone, for the server to judge",
    (typed) => {
      expect(completeUrl(typed)).toBe(typed);
      expect(looksLikeUrl(typed)).toBe(true);
    },
  );

  it.each(["", "hello", "not a url", "ada@example.com", "localhost", "example.com/a b", "/path", "a..", "."])("doesn't take %j for an address", (typed) => {
    expect(completeUrl(typed)).toBe(typed.trim());
    expect(looksLikeUrl(typed)).toBe(false);
  });
});
