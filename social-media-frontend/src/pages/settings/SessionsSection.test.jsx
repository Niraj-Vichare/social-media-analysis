import { describe, expect, it } from "vitest";
import { screen, waitFor, within } from "@testing-library/react";
import userEvent from "@testing-library/user-event";
import { http, HttpResponse } from "msw";
import { ok, server } from "@/test/server";
import { renderApp } from "@/test/render";
import { getAccessToken } from "@/api/client";

const sessions = [
  { sessionId: "11111111-1111-1111-1111-111111111111", createdAt: "2026-12-01T10:00:00Z", lastUsedAt: "2026-12-12T09:00:00Z", userAgent: "Mozilla/5.0 (Windows NT 10.0) Chrome/130.0", current: true },
  { sessionId: "22222222-2222-2222-2222-222222222222", createdAt: "2026-12-02T10:00:00Z", lastUsedAt: "2026-12-11T09:00:00Z", userAgent: "Mozilla/5.0 (iPhone; CPU iPhone OS 18_0) Safari/604.1", current: false },
];

describe("Settings sessions", () => {
  it("revokes another session", async () => {
    server.use(http.get("*/api/me/sessions", () => ok(sessions)));
    let deleted;
    server.use(http.delete("*/api/me/sessions/:id", ({ params }) => {
      deleted = params.id;
      return new HttpResponse(null, { status: 204 });
    }));
    renderApp("/settings");
    const revoke = await screen.findByRole("button", { name: /revoke session safari on ios/i });
    await userEvent.click(revoke);
    await waitFor(() => expect(deleted).toBe(sessions[1].sessionId));
    expect(await screen.findByText("Session revoked")).toBeInTheDocument();
    expect(screen.queryByText("Safari on iOS")).not.toBeInTheDocument();
    expect(screen.getByText("Chrome on Windows")).toBeInTheDocument();
  });

  it("signs out everywhere after confirmation, with the CSRF header", async () => {
    server.use(http.get("*/api/me/sessions", () => ok(sessions)));
    let csrf;
    server.use(http.post("*/api/auth/logout-all", ({ request }) => {
      csrf = request.headers.get("x-requested-with");
      return new HttpResponse(null, { status: 204 });
    }));
    renderApp("/settings");
    await userEvent.click(await screen.findByRole("button", { name: /sign out everywhere/i }));
    const dialog = await screen.findByRole("dialog", { name: /sign out everywhere\?/i });
    await userEvent.click(within(dialog).getByRole("button", { name: /sign out everywhere/i }));
    expect(await screen.findByRole("heading", { name: /sign in/i })).toBeInTheDocument();
    expect(csrf).toBe("sma-web");
    expect(getAccessToken()).toBeNull();
  });
});
