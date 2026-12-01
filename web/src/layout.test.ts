// jsdom does no layout, so this guards the rule that stops a long link or name from widening a phone page.
describe("base grid rule", () => {
  it("gives a plain grid one shrinkable column, in the base layer so grid-cols-* utilities still win", async () => {
    // vitest runs in Node, but the web build has no Node types, and importing the stylesheet gives an empty string.
    // @ts-expect-error no Node types here
    const { readFileSync } = await import("node:fs");
    const css = readFileSync("src/styles.css", "utf8") as string;
    const base = css.indexOf("@layer base");
    const rule = css.search(/\.grid\s*\{\s*grid-template-columns:\s*minmax\(0,\s*1fr\);\s*\}/);
    expect(base).toBeGreaterThanOrEqual(0);
    expect(rule).toBeGreaterThan(base);
  });
});
