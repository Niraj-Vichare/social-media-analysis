import { describe, expect, it } from "vitest";
import { screen, waitFor, within } from "@testing-library/react";
import userEvent from "@testing-library/user-event";
import { http, HttpResponse } from "msw";
import { creator, fail, ok, server } from "@/test/server";
import { renderApp } from "@/test/render";

const CURRENT = "current password 1";
const NEXT = "brand new password 2";

describe("Settings: profile", () => {
  it("saves the trimmed display name and updates the app shell", async () => {
    let body;
    server.use(http.patch("*/api/me", async ({ request }) => {
      body = await request.json();
      return ok({ ...creator, displayName: body.displayName });
    }));
    renderApp("/settings");
    const name = await screen.findByLabelText("Display name");
    expect(screen.getByRole("button", { name: "Save" })).toBeDisabled(); // nothing changed yet
    await userEvent.clear(name);
    await userEvent.type(name, "  New Name ");
    await userEvent.click(screen.getByRole("button", { name: "Save" }));
    expect(await screen.findByText("Profile updated")).toBeInTheDocument();
    expect(body).toEqual({ displayName: "New Name" });
    expect(screen.getAllByText("New Name").length).toBeGreaterThan(0); // user menu
  });

  it("shows the server's field error on the field", async () => {
    server.use(http.patch("*/api/me", () => fail(400, "Validation failed", { displayName: ["Name not allowed."] })));
    renderApp("/settings");
    await userEvent.type(await screen.findByLabelText("Display name"), "!");
    await userEvent.click(screen.getByRole("button", { name: "Save" }));
    expect(await screen.findByText("Name not allowed.")).toBeInTheDocument();
    expect(screen.getByLabelText("Display name")).toBeInvalid();
  });
});

describe("Settings: password", () => {
  async function fill(current, next, confirm) {
    await userEvent.type(await screen.findByLabelText("Current password"), current);
    await userEvent.type(screen.getByLabelText("New password"), next);
    await userEvent.type(screen.getByLabelText("Confirm new password"), confirm);
    await userEvent.click(screen.getByRole("button", { name: "Change password" }));
  }

  it("changes the password and clears the form", async () => {
    let body;
    server.use(http.post("*/api/me/password", async ({ request }) => {
      body = await request.json();
      return new HttpResponse(null, { status: 204 });
    }));
    renderApp("/settings");
    await fill(CURRENT, NEXT, NEXT);
    expect(await screen.findByText(/password changed/i)).toBeInTheDocument();
    expect(body).toEqual({ currentPassword: CURRENT, newPassword: NEXT });
    expect(screen.getByLabelText("New password")).toHaveValue("");
  });

  it("blocks reuse and a mismatched confirmation without calling the server", async () => {
    let calls = 0;
    server.use(http.post("*/api/me/password", () => { calls += 1; return new HttpResponse(null, { status: 204 }); }));
    renderApp("/settings");
    await fill(CURRENT, CURRENT, "something else");
    expect(await screen.findByText(/different from the current one/i)).toBeInTheDocument();
    expect(screen.getByText("Passwords do not match.")).toBeInTheDocument();
    expect(calls).toBe(0);
  });

  it("shows the server's rejection of a wrong current password and keeps the input", async () => {
    server.use(http.post("*/api/me/password", () => fail(400, "Current password is incorrect.")));
    renderApp("/settings");
    await fill(CURRENT, NEXT, NEXT);
    expect(await screen.findByText("Current password is incorrect.")).toBeInTheDocument();
    expect(screen.getByLabelText("New password")).toHaveValue(NEXT);
  });
});

describe("Settings: Instagram", () => {
  const connected = { ...creator, instagram: { connected: true, username: "demo_creator", tokenStatus: "expired" } };

  it("connects with demo values and never keeps the token on the page", async () => {
    let body;
    server.use(http.post("*/api/creator/instagram", async ({ request }) => {
      body = await request.json();
      return ok({ ...connected, instagram: { ...connected.instagram, tokenStatus: "valid" } });
    }));
    const { container } = renderApp("/settings");
    await userEvent.click(await screen.findByRole("button", { name: /fill demo values/i }));
    expect(screen.getByLabelText("Access token")).toHaveAttribute("type", "password");
    await userEvent.click(screen.getByRole("button", { name: "Connect" }));
    expect(await screen.findByText("Connected as @demo_creator")).toBeInTheDocument();
    expect(screen.getByText("Token valid")).toBeInTheDocument();
    expect(body.instagramUserId).toMatch(/^[1-9][0-9]{16}$/);
    expect(new Date(body.expiresAt).getTime()).toBeGreaterThan(Date.now());
    expect(container.innerHTML).not.toContain(body.accessToken);
  });

  it("validates before calling the server and shows server field errors", async () => {
    let calls = 0;
    server.use(http.post("*/api/creator/instagram", () => {
      calls += 1;
      return fail(400, "Validation failed", { username: ["Unknown username."] });
    }));
    renderApp("/settings");
    await userEvent.click(await screen.findByRole("button", { name: "Connect" }));
    expect(await screen.findByText(/must be 1-32 digits/i)).toBeInTheDocument();
    expect(calls).toBe(0);
    await userEvent.click(screen.getByRole("button", { name: /fill demo values/i }));
    await userEvent.click(screen.getByRole("button", { name: "Connect" }));
    expect(await screen.findByText("Unknown username.")).toBeInTheDocument();
    expect(calls).toBe(1);
  });

  it("disconnects only after confirmation", async () => {
    let current = connected;
    let deletes = 0;
    server.use(
      http.get("*/api/me", () => ok(current)),
      http.delete("*/api/creator/instagram", () => {
        deletes += 1;
        current = creator;
        return new HttpResponse(null, { status: 204 });
      }),
    );
    renderApp("/settings");
    expect(await screen.findByText("Token expired")).toBeInTheDocument();
    await userEvent.click(screen.getByRole("button", { name: "Disconnect" }));
    const dialog = await screen.findByRole("dialog", { name: /disconnect instagram/i });
    expect(deletes).toBe(0);
    await userEvent.click(within(dialog).getByRole("button", { name: "Disconnect" }));
    expect(await screen.findByText("Instagram account disconnected")).toBeInTheDocument();
    await waitFor(() => expect(screen.getByRole("button", { name: "Connect" })).toBeInTheDocument());
    expect(deletes).toBe(1);
  });
});
