import { describe, expect, it } from "vitest";
import { spread } from "../lib/spread";

describe("spread", () => {
  it("leaves positions that are far enough apart", () => {
    expect(spread([100, 20, 60], 16, 0, 200)).toEqual([100, 20, 60]);
  });
  it("moves equal positions apart in their order", () => {
    expect(spread([50, 50, 50], 16, 0, 200)).toEqual([50, 66, 82]);
  });
  it("stays above the bottom", () => {
    expect(spread([199, 200, 200], 16, 0, 200)).toEqual([168, 184, 200]);
  });
  it("accepts nothing", () => {
    expect(spread([], 16, 0, 200)).toEqual([]);
  });
});
