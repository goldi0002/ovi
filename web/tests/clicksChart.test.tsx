import { render, screen } from "@testing-library/react";
import { expect, it } from "vitest";
import { ClicksChart } from "../src/components/StatsDialog";

const days = (n: number) =>
  Array.from({ length: n }, (_, i) => ({ date: new Date(Date.UTC(2026, 8, 1 + i)).toISOString().slice(0, 10), clicks: i + 1 }));

// 89 gaps of 3px are wider than a phone's chart, which left the bars no width at all.
it("closes up the gaps of a 90 day chart on phones, so its bars stay visible", () => {
  const { rerender } = render(<ClicksChart daily={days(90)} />);
  expect(screen.getByRole("img")).toHaveClass("gap-px", "sm:gap-[3px]");
  rerender(<ClicksChart daily={days(30)} />);
  expect(screen.getByRole("img")).toHaveClass("gap-[3px]");
  expect(screen.getByRole("img")).not.toHaveClass("gap-px");
});
