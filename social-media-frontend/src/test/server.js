import { http, HttpResponse } from "msw";
import { setupServer } from "msw/node";

export const TRACE_ID = "00-trace-test-01";

/** Success envelope (TARGET_SPEC §3). */
export function ok(data, status = 200) {
  return HttpResponse.json(
    { success: true, message: "Success", data, statusCode: status, traceId: TRACE_ID, timestamp: new Date().toISOString(), errors: null },
    { status },
  );
}

/** Error envelope. */
export function fail(status, message, errors = null, headers = {}) {
  return HttpResponse.json(
    { success: false, message, data: null, statusCode: status, traceId: TRACE_ID, timestamp: new Date().toISOString(), errors },
    { status, headers },
  );
}

export function paged(items, { page = 1, pageSize = 20, totalCount = items.length } = {}) {
  return { items, page, pageSize, totalCount, totalPages: Math.max(1, Math.ceil(totalCount / pageSize)) };
}

export const creator = {
  creatorId: 1001,
  email: "ava@example.com",
  displayName: "Ava Creator",
  createdAt: "2026-12-01T10:00:00Z",
  instagram: { connected: false, username: null, tokenStatus: null },
};

export function makeComment(overrides = {}) {
  return {
    commentId: "c1",
    postId: "p1",
    username: "travel_vibes",
    text: "Love this place!",
    createdAt: "2026-12-10T08:00:00Z",
    isSpam: false,
    spamScore: 0.12,
    language: "en",
    languageConfidence: 0.99,
    contentLabel: "positive",
    contentConfidence: 0.91,
    contentTier: "tier1",
    moderationStatus: "pending",
    degraded: false,
    ...overrides,
  };
}

export function makeQueueItem(overrides = {}) {
  return {
    queueId: 1,
    commentId: "c1",
    postId: "p1",
    username: "maybe_spam",
    text: "Check my profile for deals",
    commentCreatedAt: "2026-12-10T08:00:00Z",
    spamScore: 0.55,
    isSpam: false,
    reason: "spam_score_uncertain",
    status: "pending",
    reviewedBy: null,
    reviewedAt: null,
    note: null,
    createdAt: "2026-12-10T08:00:05Z",
    ...overrides,
  };
}

export const emptyOverview = {
  totalComments: 0, spamComments: 0, spamRate: 0, pendingModeration: 0, approved: 0, rejected: 0,
  languages: [], labels: [], degradedCount: 0,
};

/** Defaults: a signed-in session and empty data everywhere. Tests override with server.use(...). */
export const defaultHandlers = [
  http.post("*/api/auth/refresh", () => ok({ accessToken: "token-1", expiresIn: 900, creator })),
  http.post("*/api/auth/logout", () => new HttpResponse(null, { status: 204 })),
  http.post("*/api/auth/logout-all", () => new HttpResponse(null, { status: 204 })),
  http.get("*/api/analytics/overview", () => ok(emptyOverview)),
  http.get("*/api/analytics/timeseries", () => ok([])),
  http.get("*/api/comments", () => ok(paged([]))),
  http.get("*/api/moderation/queue", () => ok(paged([]))),
  http.get("*/api/spam/feed", () => ok(paged([]))),
  http.get("*/api/me", () => ok(creator)),
  http.get("*/api/me/sessions", () => ok([])),
];

export const server = setupServer(...defaultHandlers);
