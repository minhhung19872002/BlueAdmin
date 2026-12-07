import { adoptionActions } from "../lib/adoptionActions";

const cat = (
  key: string,
  percent: number | null,
  activeUsers = 0,
  measured = true,
) => ({ key, measured, activeUsers, percent, products: [] });

describe("adoptionActions", () => {
  it("recommends the measured categories under the threshold, weakest first", () => {
    const a = adoptionActions(
      [
        cat("communication", 80, 8),
        cat("meetings", 40, 4),
        cat("teamwork", 10, 1),
        cat("mobility", null, 0, false),
      ],
      10,
    );
    expect(a.map((x) => x.category)).toEqual(["teamwork", "meetings"]);
    expect(a[0]).toMatchObject({ priority: "high", inactive: 9 });
    expect(a[1]).toMatchObject({ priority: "medium", inactive: 6 });
  });

  it("has no inactive count without the member count, and nothing when every category is well used", () => {
    expect(
      adoptionActions([cat("meetings", 20, 2)], null)[0].inactive,
    ).toBeNull();
    expect(adoptionActions([cat("meetings", 90, 9)], 10)).toEqual([]);
  });
});
