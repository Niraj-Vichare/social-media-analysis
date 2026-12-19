import { describe, expect, it } from "vitest";
import { screen } from "@testing-library/react";
import axe from "axe-core";
import { http } from "msw";
import { fail, makeComment, ok, paged, server } from "@/test/server";
import { renderApp } from "@/test/render";

// jsdom can't compute layout/colour, so contrast is checked manually (see summary), not here.
async function violations(container) {
  const result = await axe.run(container, { rules: { "color-contrast": { enabled: false } } });
  return result.violations.map((v) => `${v.id}: ${v.nodes.map((n) => n.target.join(" ")).join(", ")}`);
}

describe("a11y smoke (axe-core)", () => {
  it("login page has no detectable violations", async () => {
    server.use(http.post("*/api/auth/refresh", () => fail(401, "Session expired or invalid.")));
    const { container } = renderApp("/login");
    await screen.findByRole("heading", { name: /sign in/i });
    expect(await violations(container)).toEqual([]);
  });

  it("comments page has no detectable violations", async () => {
    server.use(http.get("*/api/comments", () => ok(paged([makeComment()]))));
    const { container } = renderApp("/comments");
    await screen.findByText("Love this place!");
    expect(await violations(container)).toEqual([]);
  });
});
