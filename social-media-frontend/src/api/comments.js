import { api, unwrap } from "./client";

/** Drops empty values so the query string carries only active filters. */
function compact(params) {
  return Object.fromEntries(
    Object.entries(params).filter(([, v]) => v !== undefined && v !== null && v !== ""),
  );
}

/**
 * GET /comments — paged, tenant-scoped list.
 * @param {{ page?: number, pageSize?: number, search?: string, isSpam?: boolean|string, status?: string,
 *   language?: string, label?: string, from?: string, to?: string, sort?: 'createdAt'|'spamScore', order?: 'asc'|'desc' }} params
 * @param {{ signal?: AbortSignal }} [options] abort signal for stale-request cancellation.
 * @returns {Promise<{ items: object[], page: number, pageSize: number, totalCount: number, totalPages: number }>}
 */
export async function listComments(params, { signal } = {}) {
  return unwrap(await api.get("/comments", { params: compact(params), signal }));
}

/** GET /comments/{commentId} — detail with `signalScores`, `triggeredSignals`, `degradedServices`. */
export async function getComment(commentId, { signal } = {}) {
  return unwrap(await api.get(`/comments/${encodeURIComponent(commentId)}`, { signal }));
}

/**
 * PATCH /comments/{commentId}/moderation — approve/reject any of the creator's comments (D5: can reverse a spam flag).
 * No note is sent: the backend drops it when there is no queue row (TD-MOD-01).
 * @param {string} commentId
 * @param {'approve'|'reject'} decision
 */
export async function decideComment(commentId, decision) {
  return unwrap(await api.patch(`/comments/${encodeURIComponent(commentId)}/moderation`, { decision }));
}

/** GET /moderation/queue `{ page, pageSize, status }` → paged ModerationItemDto. */
export async function listModerationQueue(params, { signal } = {}) {
  return unwrap(await api.get("/moderation/queue", { params: compact(params), signal }));
}

/**
 * PATCH /moderation/queue/{queueId} `{ decision, note? }` (note ≤ 500 chars) → updated item. Idempotent.
 * @param {number} queueId
 * @param {{ decision: 'approve'|'reject', note?: string }} body
 */
export async function decideQueueItem(queueId, { decision, note }) {
  const body = note && note.trim() ? { decision, note: note.trim() } : { decision };
  return unwrap(await api.patch(`/moderation/queue/${queueId}`, body));
}

/** GET /spam/feed `{ page, pageSize }` → paged CommentDto. */
export async function getSpamFeed(params, { signal } = {}) {
  return unwrap(await api.get("/spam/feed", { params: compact(params), signal }));
}

/** GET /analytics/overview `{ from, to }` (default: last 30 days on the server). */
export async function getAnalyticsOverview(params, { signal } = {}) {
  return unwrap(await api.get("/analytics/overview", { params: compact(params), signal }));
}

/**
 * GET /analytics/timeseries `{ from, to, interval=day, timeZone }` → `[{ bucket, total, spam }]`.
 * Days are counted in the browser's time zone, so they match the dates the user picks and the chart labels.
 */
export async function getAnalyticsTimeseries(params, { signal } = {}) {
  return unwrap(await api.get("/analytics/timeseries", { params: compact({ interval: "day", timeZone: Intl.DateTimeFormat().resolvedOptions().timeZone, ...params }), signal })) ?? [];
}
