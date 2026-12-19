import { keepPreviousData, useMutation, useQuery, useQueryClient } from "@tanstack/react-query";
import {
  decideComment,
  decideQueueItem,
  getAnalyticsOverview,
  getAnalyticsTimeseries,
  getComment,
  getSpamFeed,
  listComments,
  listModerationQueue,
} from "@/api/comments";

/** Query keys, so invalidation stays consistent. */
export const queryKeys = {
  comments: (params) => ["comments", "list", params],
  comment: (id) => ["comments", "detail", id],
  moderation: (status, page, pageSize) => ["moderation", status, page, pageSize],
  spam: (page, pageSize) => ["spam", page, pageSize],
  overview: (range) => ["analytics", "overview", range],
  timeseries: (range) => ["analytics", "timeseries", range],
};

/** Everything a moderation decision can change. */
function invalidateAfterDecision(queryClient) {
  return Promise.all(
    ["comments", "moderation", "spam", "analytics"].map((k) => queryClient.invalidateQueries({ queryKey: [k] })),
  );
}

/**
 * Paged comment list. The previous page stays visible while the next loads; a superseded request is aborted
 * (React Query passes `signal` to axios).
 * @param {object} params query params for GET /comments
 */
export function useComments(params) {
  return useQuery({
    queryKey: queryKeys.comments(params),
    queryFn: ({ signal }) => listComments(params, { signal }),
    placeholderData: keepPreviousData,
  });
}

/** Comment detail (signal scores, triggered signals, degraded services); fetched only when `enabled`. */
export function useCommentDetail(commentId, enabled = true) {
  return useQuery({
    queryKey: queryKeys.comment(commentId),
    queryFn: ({ signal }) => getComment(commentId, { signal }),
    enabled: Boolean(commentId) && enabled,
  });
}

/**
 * Approve/reject any comment via PATCH /comments/{id}/moderation. Variables: `{ commentId, decision }`.
 * Invalidates comments, moderation, spam and analytics on success.
 */
export function useCommentDecision() {
  const queryClient = useQueryClient();
  return useMutation({
    mutationFn: ({ commentId, decision }) => decideComment(commentId, decision),
    onSuccess: () => invalidateAfterDecision(queryClient),
  });
}

/** Paged moderation queue for one status tab. */
export function useModerationQueue({ status, page, pageSize }) {
  return useQuery({
    queryKey: queryKeys.moderation(status, page, pageSize),
    queryFn: ({ signal }) => listModerationQueue({ status, page, pageSize }, { signal }),
    placeholderData: keepPreviousData,
  });
}

/**
 * Queue decision with optimistic update: the item leaves the current tab immediately and is restored
 * (rollback) if the server rejects the change. Variables: `{ queueId, decision, note? }`.
 * @param {{ status: string, page: number, pageSize: number }} view the currently displayed queue page
 */
export function useQueueDecision(view) {
  const queryClient = useQueryClient();
  const key = queryKeys.moderation(view.status, view.page, view.pageSize);
  return useMutation({
    mutationFn: ({ queueId, decision, note }) => decideQueueItem(queueId, { decision, note }),
    onMutate: async ({ queueId }) => {
      await queryClient.cancelQueries({ queryKey: key });
      const previous = queryClient.getQueryData(key);
      if (previous) {
        queryClient.setQueryData(key, {
          ...previous,
          items: previous.items.filter((i) => i.queueId !== queueId),
          totalCount: Math.max(0, previous.totalCount - 1),
        });
      }
      return { previous };
    },
    onError: (_error, _vars, context) => {
      if (context?.previous) queryClient.setQueryData(key, context.previous);
    },
    onSettled: () => invalidateAfterDecision(queryClient),
  });
}

/** Paged spam feed. */
export function useSpamFeed({ page, pageSize }) {
  return useQuery({
    queryKey: queryKeys.spam(page, pageSize),
    queryFn: ({ signal }) => getSpamFeed({ page, pageSize }, { signal }),
    placeholderData: keepPreviousData,
  });
}

/** Analytics overview for an ISO `{ from?, to? }` window (server default: last 30 days). */
export function useAnalyticsOverview(range = {}) {
  return useQuery({
    queryKey: queryKeys.overview(range),
    queryFn: ({ signal }) => getAnalyticsOverview(range, { signal }),
  });
}

/** Daily `{ bucket, total, spam }` series for an ISO `{ from?, to? }` window. */
export function useAnalyticsTimeseries(range = {}) {
  return useQuery({
    queryKey: queryKeys.timeseries(range),
    queryFn: ({ signal }) => getAnalyticsTimeseries(range, { signal }),
  });
}
