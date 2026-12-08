import { describe, expect, it } from "vitest";
import { pageHeading } from "../lib/pageTitle";

describe("pageHeading", () => {
  it("collapses whitespace of the heading", () => {
    expect(pageHeading("  Người dùng\n  đang hoạt động ")).toBe(
      "Người dùng đang hoạt động",
    );
  });

  it("has no page part while the page has no heading", () => {
    expect(pageHeading(undefined)).toBeNull();
    expect(pageHeading(null)).toBeNull();
    expect(pageHeading("   ")).toBeNull();
  });
});
