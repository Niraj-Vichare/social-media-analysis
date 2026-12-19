import { describe, expect, it } from "vitest";
import { loginPathFor, safeReturnTo } from "./return-to";

describe("safeReturnTo", () => {
  it.each([
    ["/comments?status=pending", "/comments?status=pending"],
    ["/settings", "/settings"],
    ["/", "/"],
  ])("allows in-app path %s", (input, expected) => {
    expect(safeReturnTo(input)).toBe(expected);
  });

  it.each([
    "https://evil.example/comments",
    "//evil.example/comments",
    "/\\evil.example",
    "javascript:alert(1)",
    "/admin",
    "/login",
    "",
    null,
    undefined,
  ])("rejects %s", (input) => {
    expect(safeReturnTo(input)).toBe("/");
  });

  it("builds a login path with an encoded returnTo", () => {
    expect(loginPathFor("/comments", "?status=pending")).toBe("/login?returnTo=%2Fcomments%3Fstatus%3Dpending");
    expect(loginPathFor("/")).toBe("/login");
  });
});
