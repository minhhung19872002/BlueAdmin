import { describe, expect, it } from "vitest";
import { fold, searchSettings, type SettingEntry } from "../lib/settingsSearch";

const entries: SettingEntry[] = [
  {
    label: "Chính sách mật khẩu",
    section: "Bảo mật & quyền riêng tư",
    path: "/settings/security",
  },
  {
    label: "Đặt lại mật khẩu tự phục vụ",
    section: "Bảo mật & quyền riêng tư",
    path: "/settings/security",
  },
  { label: "Thương hiệu", section: "Hồ sơ tổ chức", path: "/settings/profile" },
  {
    label: "BlueMail",
    section: "Cài đặt tổ chức",
    path: "/settings/services/MAIL",
  },
];

describe("settings search", () => {
  it("ignores case and Vietnamese diacritics", () => {
    expect(fold("Đặt lại MẬT KHẨU")).toBe("dat lai mat khau");
    expect(searchSettings(entries, "mat khau").map((e) => e.label)).toEqual([
      "Chính sách mật khẩu",
      "Đặt lại mật khẩu tự phục vụ",
    ]);
  });

  it("needs every word, in any order", () => {
    expect(searchSettings(entries, "khau dat").map((e) => e.label)).toEqual([
      "Đặt lại mật khẩu tự phục vụ",
    ]);
    expect(searchSettings(entries, "mat khau thuong")).toEqual([]);
  });

  it("puts matches on the name before matches on the page", () => {
    expect(searchSettings(entries, "bao mat").map((e) => e.label)).toEqual([
      "Chính sách mật khẩu",
      "Đặt lại mật khẩu tự phục vụ",
    ]);
    expect(searchSettings(entries, "mail")[0].path).toBe(
      "/settings/services/MAIL",
    );
  });

  it("finds nothing for an empty query", () => {
    expect(searchSettings(entries, "   ")).toEqual([]);
  });
});
