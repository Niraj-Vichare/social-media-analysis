import { describe, expect, it, vi } from "vitest";
import { http, HttpResponse } from "msw";
import { fail, ok, server, TRACE_ID } from "@/test/server";
import { api, ApiError, getAccessToken, onSessionExpired, refreshSession, setAccessToken, toApiError, unwrap } from "./client";
import { listComments } from "./comments";

describe("envelope unwrapping", () => {
  it("returns envelope data for a successful request", async () => {
    server.use(http.get("*/api/me", () => ok({ creatorId: 7 })));
    expect(unwrap(await api.get("/me"))).toEqual({ creatorId: 7 });
  });

  it("returns null for 204", () => {
    expect(unwrap({ status: 204, data: "" })).toBeNull();
  });
});

describe("error mapping", () => {
  it("maps a 400 envelope to ApiError with field errors and traceId", async () => {
    server.use(http.get("*/api/comments", () => fail(400, "One or more validation errors occurred.", { pageSize: ["pageSize must be between 1 and 100"] })));
    const error = await listComments({ pageSize: 500 }).catch((e) => e);
    expect(error).toBeInstanceOf(ApiError);
    expect(error.status).toBe(400);
    expect(error.message).toBe("One or more validation errors occurred.");
    expect(error.fieldErrors).toEqual({ pageSize: ["pageSize must be between 1 and 100"] });
    expect(error.traceId).toBe(TRACE_ID);
  });

  it("uses a generic message for 5xx but keeps the traceId", async () => {
    server.use(http.get("*/api/comments", () => fail(500, "System.NullReferenceException at ...")));
    const error = await listComments({}).catch((e) => e);
    expect(error.status).toBe(500);
    expect(error.message).not.toMatch(/Exception/);
    expect(error.traceId).toBe(TRACE_ID);
  });

  it("maps 429 with Retry-After to a friendly message and retryAfter seconds", () => {
    const error = toApiError({ response: { status: 429, headers: { "retry-after": "42" }, data: { message: "Too many requests." } } });
    expect(error.status).toBe(429);
    expect(error.retryAfter).toBe(42);
    expect(error.message).toBe("Too many attempts. Try again in 42 seconds.");
  });

  it("maps a missing response to status 0 (network error)", async () => {
    server.use(http.get("*/api/comments", () => HttpResponse.error()));
    const error = await listComments({}).catch((e) => e);
    expect(error).toBeInstanceOf(ApiError);
    expect(error.status).toBe(0);
  });

  it("propagates cancellation instead of converting it", async () => {
    const controller = new AbortController();
    const promise = listComments({}, { signal: controller.signal });
    controller.abort();
    const error = await promise.catch((e) => e);
    expect(error).not.toBeInstanceOf(ApiError);
    expect(error.name).toBe("CanceledError");
  });
});

describe("token refresh", () => {
  it("sends the CSRF header and stores the access token in memory", async () => {
    let csrf;
    server.use(
      http.post("*/api/auth/refresh", ({ request }) => {
        csrf = request.headers.get("x-requested-with");
        return ok({ accessToken: "fresh", expiresIn: 900, creator: {} });
      }),
    );
    await refreshSession();
    expect(csrf).toBe("sma-web");
    expect(getAccessToken()).toBe("fresh");
    expect(window.localStorage.length).toBe(0);
    expect(window.sessionStorage.length).toBe(0);
  });

  it("single-flights concurrent 401s: one refresh, every request retried with the new token", async () => {
    setAccessToken("stale");
    let refreshCalls = 0;
    const seen = [];
    server.use(
      http.post("*/api/auth/refresh", async () => {
        refreshCalls += 1;
        await new Promise((r) => setTimeout(r, 20));
        return ok({ accessToken: "fresh", expiresIn: 900, creator: {} });
      }),
      http.get("*/api/comments", ({ request }) => {
        const auth = request.headers.get("authorization");
        seen.push(auth);
        return auth === "Bearer fresh" ? ok({ items: [], page: 1, pageSize: 20, totalCount: 0, totalPages: 1 }) : fail(401, "Unauthorized");
      }),
    );
    const results = await Promise.all([listComments({ page: 1 }), listComments({ page: 2 }), listComments({ page: 3 })]);
    expect(refreshCalls).toBe(1);
    expect(results).toHaveLength(3);
    expect(seen.filter((a) => a === "Bearer fresh")).toHaveLength(3);
  });

  it("notifies the session-expired handler when the refresh itself returns 401", async () => {
    setAccessToken("stale");
    const expired = vi.fn();
    const unsubscribe = onSessionExpired(expired);
    server.use(
      http.post("*/api/auth/refresh", () => fail(401, "Session expired or invalid.")),
      http.get("*/api/comments", () => fail(401, "Unauthorized")),
    );
    const error = await listComments({}).catch((e) => e);
    unsubscribe();
    expect(error.status).toBe(401);
    expect(expired).toHaveBeenCalledTimes(1);
    expect(getAccessToken()).toBeNull();
  });
});
