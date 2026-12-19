import { describe, expect, it } from "vitest";
import { screen, waitFor } from "@testing-library/react";
import userEvent from "@testing-library/user-event";
import { http, HttpResponse } from "msw";
import { creator, fail, ok, server } from "@/test/server";
import { renderApp } from "@/test/render";
import { getAccessToken } from "@/api/client";

describe("AuthProvider", () => {
  it("restores the session via refresh on load", async () => {
    renderApp("/");
    expect(await screen.findByRole("heading", { name: /welcome back, ava creator/i })).toBeInTheDocument();
    expect(getAccessToken()).toBe("token-1");
  });

  it("treats a 401 from refresh as no session and shows the login page", async () => {
    server.use(http.post("*/api/auth/refresh", () => fail(401, "Session expired or invalid.")));
    renderApp("/");
    expect(await screen.findByRole("heading", { name: /sign in/i })).toBeInTheDocument();
    expect(screen.queryByText(/forgot/i)).not.toBeInTheDocument();
  });

  it("shows a retryable error when the server is unreachable during restore", async () => {
    let calls = 0;
    server.use(
      http.post("*/api/auth/refresh", () => {
        calls += 1;
        return calls === 1 ? HttpResponse.error() : ok({ accessToken: "token-2", expiresIn: 900, creator });
      }),
    );
    renderApp("/");
    await userEvent.click(await screen.findByRole("button", { name: /retry/i }));
    expect(await screen.findByRole("heading", { name: /welcome back/i })).toBeInTheDocument();
  });

  it("logout calls the API with the CSRF header and clears the session", async () => {
    let csrf;
    server.use(
      http.post("*/api/auth/logout", ({ request }) => {
        csrf = request.headers.get("x-requested-with");
        return new HttpResponse(null, { status: 204 });
      }),
    );
    renderApp("/");
    await userEvent.click(await screen.findByRole("button", { name: /account menu for ava creator/i }));
    await userEvent.click(await screen.findByRole("menuitem", { name: /sign out/i }));
    expect(await screen.findByRole("heading", { name: /sign in/i })).toBeInTheDocument();
    expect(csrf).toBe("sma-web");
    expect(getAccessToken()).toBeNull();
    expect(screen.getByTestId("location")).toHaveTextContent(/^\/login/);
  });

  it("signs in, keeps the token in memory only, and honours a safe returnTo", async () => {
    server.use(
      http.post("*/api/auth/refresh", () => fail(401, "Session expired or invalid.")),
      http.post("*/api/auth/login", () => ok({ accessToken: "token-login", expiresIn: 900, creator })),
    );
    renderApp("/comments?status=pending");
    await screen.findByRole("heading", { name: /sign in/i });
    expect(screen.getByTestId("location")).toHaveTextContent("/login?returnTo=%2Fcomments%3Fstatus%3Dpending");

    await userEvent.type(screen.getByLabelText(/email/i), "ava@example.com");
    await userEvent.type(screen.getByLabelText(/password/i), "correct horse battery");
    await userEvent.click(screen.getByRole("button", { name: /^sign in$/i }));

    expect(await screen.findByRole("heading", { name: /^comments$/i })).toBeInTheDocument();
    expect(screen.getByTestId("location")).toHaveTextContent("/comments?status=pending");
    expect(getAccessToken()).toBe("token-login");
    expect(Object.keys(window.localStorage)).toEqual([]);
    expect(window.sessionStorage.length).toBe(0);
  });

  it("ignores an off-site returnTo after login", async () => {
    server.use(
      http.post("*/api/auth/refresh", () => fail(401, "Session expired or invalid.")),
      http.post("*/api/auth/login", () => ok({ accessToken: "t", expiresIn: 900, creator })),
    );
    renderApp("/login?returnTo=%2F%2Fevil.example%2Fcomments");
    await userEvent.type(await screen.findByLabelText(/email/i), "ava@example.com");
    await userEvent.type(screen.getByLabelText(/password/i), "correct horse battery");
    await userEvent.click(screen.getByRole("button", { name: /^sign in$/i }));
    await waitFor(() => expect(screen.getByTestId("location")).toHaveTextContent(/^\/$/));
  });

  it("shows a friendly 429 message using Retry-After and disables submit", async () => {
    server.use(
      http.post("*/api/auth/refresh", () => fail(401, "Session expired or invalid.")),
      http.post("*/api/auth/login", () => fail(429, "Too many requests. Try again later.", null, { "Retry-After": "30" })),
    );
    renderApp("/login");
    await userEvent.type(await screen.findByLabelText(/email/i), "ava@example.com");
    await userEvent.type(screen.getByLabelText(/password/i), "whatever-password");
    await userEvent.click(screen.getByRole("button", { name: /^sign in$/i }));
    expect(await screen.findByText("Too many attempts. Try again in 30 seconds.")).toBeInTheDocument();
    expect(screen.getByRole("button", { name: /try again in/i })).toBeDisabled();
  });

  it("redirects a signed-in user away from /login", async () => {
    renderApp("/login");
    expect(await screen.findByRole("heading", { name: /welcome back/i })).toBeInTheDocument();
    expect(screen.getByTestId("location")).toHaveTextContent(/^\/$/);
  });

  it("register validates the password length client-side before calling the API", async () => {
    server.use(http.post("*/api/auth/refresh", () => fail(401, "Session expired or invalid.")));
    let called = false;
    server.use(http.post("*/api/auth/register", () => { called = true; return ok({ creator }, 201); }));
    renderApp("/register");
    await userEvent.type(await screen.findByLabelText(/display name/i), "Ava");
    await userEvent.type(screen.getByLabelText(/^email$/i), "ava@example.com");
    await userEvent.type(screen.getByLabelText(/^password$/i), "short");
    await userEvent.type(screen.getByLabelText(/confirm password/i), "short");
    await userEvent.click(screen.getByRole("button", { name: /create account/i }));
    expect(await screen.findByText("Password must be at least 12 characters.")).toBeInTheDocument();
    expect(called).toBe(false);
  });
});
