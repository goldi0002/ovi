// What a crawler or answer engine reads without running the UI: the head of index.html and its no-JavaScript fallback.
// vitest runs in Node, but the web build has no Node types.
async function indexHtml(): Promise<string> {
  // @ts-expect-error no Node types here
  const { readFileSync } = await import("node:fs");
  return readFileSync("index.html", "utf8") as string;
}

describe("home page for crawlers", () => {
  it("says in its descriptions that Ovi is open source, self-hostable and stores no IPs", async () => {
    const html = await indexHtml();
    for (const name of ['name="description"', 'property="og:description"', 'name="twitter:description"']) {
      const at = html.indexOf(name);
      expect(at, name).toBeGreaterThan(-1);
      const content = /content="([^"]*)"/.exec(html.slice(at, at + 400))![1]!;
      expect(content, name).toMatch(/open-source/i);
      expect(content, name).toMatch(/self-host/i);
      expect(content, name).toMatch(/no IP addresses/i);
    }
  });

  it("repeats the facts in the no-JavaScript text, with links to the guides and the source", async () => {
    const html = await indexHtml();
    const text = html.slice(html.indexOf("<noscript>"), html.indexOf("</noscript>"));
    expect(text).toMatch(/open source \(AGPL-3\.0\)/);
    expect(text).toMatch(/self-host/i);
    expect(text).toMatch(/Docker/);
    expect(text).toMatch(/no IP\s+addresses/);
    for (const href of ["/self-host", "/bitly-alternative", "/url-shortener-api", "https://github.com/goldi0002/ovi"])
      expect(text).toContain(`href="${href}"`);
  });

  it("keeps the structured data valid JSON and answers 'Can I run Ovi myself?'", async () => {
    const html = await indexHtml();
    const json = JSON.parse(/<script type="application\/ld\+json">([\s\S]*?)<\/script>/.exec(html)![1]!) as { "@graph": { "@type": string; mainEntity?: { name: string }[] }[] };
    const faq = json["@graph"].find((n) => n["@type"] === "FAQPage")!;
    expect(faq.mainEntity!.map((q) => q.name)).toContain("Can I run Ovi myself?");
  });
});
