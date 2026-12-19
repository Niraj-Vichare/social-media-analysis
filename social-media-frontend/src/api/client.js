import axios from "axios";

/** Header the creator-service requires on refresh, logout and logout-all (CSRF guard, TARGET_SPEC §2). */
export const CSRF_HEADER = { "X-Requested-With": "sma-web" };

const GENERIC_ERROR = "Something went wrong. Please try again.";
const NETWORK_ERROR = "Can't reach the server. Check your connection and try again.";

/**
 * Typed error for every failed API call.
 * - `status`: HTTP status (0 = network failure / no response).
 * - `message`: safe, user-facing text (server envelope message or a generic fallback; never exception text).
 * - `fieldErrors`: `{ field: string[] }` from the envelope `errors`, or `{}`.
 * - `traceId`: server trace id for support, when the server returned one.
 * - `retryAfter`: seconds from the `Retry-After` header on 429, else null.
 */
export class ApiError extends Error {
  constructor({ status, message, fieldErrors = {}, traceId = null, retryAfter = null }) {
    super(message);
    this.name = "ApiError";
    this.status = status;
    this.fieldErrors = fieldErrors;
    this.traceId = traceId;
    this.retryAfter = retryAfter;
  }
}

/**
 * Converts an axios error (or anything thrown) into an {@link ApiError}.
 * Cancellations are returned unchanged so callers can ignore them.
 * @param {unknown} error
 * @returns {ApiError | unknown}
 */
export function toApiError(error) {
  if (error instanceof ApiError || axios.isCancel(error)) return error;
  const response = error?.response;
  if (!response) return new ApiError({ status: 0, message: NETWORK_ERROR });

  const body = response.data && typeof response.data === "object" ? response.data : {};
  const status = response.status;
  const retryHeader = Number.parseInt(response.headers?.["retry-after"], 10);
  const retryAfter = status === 429 && Number.isFinite(retryHeader) ? retryHeader : null;
  let message = typeof body.message === "string" && body.message ? body.message : GENERIC_ERROR;
  if (status === 429) {
    message = retryAfter
      ? `Too many attempts. Try again in ${retryAfter} second${retryAfter === 1 ? "" : "s"}.`
      : "Too many attempts. Please wait a moment and try again.";
  } else if (status >= 500) {
    message = GENERIC_ERROR;
  }
  return new ApiError({
    status,
    message,
    fieldErrors: body.errors && typeof body.errors === "object" ? body.errors : {},
    traceId: body.traceId ?? null,
    retryAfter,
  });
}

/**
 * Returns the envelope's `data` (TARGET_SPEC §3), or null for 204 / empty bodies.
 * @param {import("axios").AxiosResponse} response
 */
export function unwrap(response) {
  if (response.status === 204 || response.data == null || response.data === "") return null;
  return response.data.data ?? null;
}

/** The single axios instance. Same-origin by default, so the HttpOnly refresh cookie travels without `withCredentials`. */
export const api = axios.create({
  baseURL: import.meta.env.VITE_API_BASE_URL ?? "/api",
  headers: { Accept: "application/json" },
  timeout: 20000,
});

// ---- session state (memory only; nothing auth-related is ever persisted) ----
let accessToken = null;
let refreshInFlight = null;
let sessionExpiredHandler = null;

/** @returns {string | null} the current in-memory access token. */
export function getAccessToken() {
  return accessToken;
}

/** Sets or clears the in-memory access token. */
export function setAccessToken(token) {
  accessToken = token || null;
}

/** Registers the callback run when a refresh fails with 401 (the session is gone). Returns an unsubscribe function. */
export function onSessionExpired(handler) {
  sessionExpiredHandler = handler;
  return () => {
    if (sessionExpiredHandler === handler) sessionExpiredHandler = null;
  };
}

/**
 * Single-flight session refresh: concurrent callers share one `POST /auth/refresh` request,
 * because the server rotates the refresh cookie on every call.
 * Resolves to `{ accessToken, expiresIn, creator }`; rejects with an {@link ApiError} (401 = no session).
 */
export function refreshSession() {
  if (!refreshInFlight) {
    refreshInFlight = api
      .post("/auth/refresh", null, { headers: CSRF_HEADER, skipAuthRefresh: true })
      .then((res) => {
        const data = unwrap(res);
        setAccessToken(data?.accessToken);
        return data;
      })
      .catch((err) => {
        const apiError = toApiError(err);
        if (apiError?.status === 401) setAccessToken(null);
        throw apiError;
      })
      .finally(() => {
        refreshInFlight = null;
      });
  }
  return refreshInFlight;
}

api.interceptors.request.use(async (config) => {
  // Requests issued while a refresh is running wait for it, so they don't 401 with a stale token.
  if (refreshInFlight && !config.skipAuthRefresh) {
    await refreshInFlight.catch(() => undefined);
  }
  if (accessToken) config.headers.Authorization = `Bearer ${accessToken}`;
  return config;
});

api.interceptors.response.use(
  (response) => response,
  async (error) => {
    const config = error?.config;
    if (error?.response?.status === 401 && config && !config.skipAuthRefresh && !config._retried) {
      config._retried = true;
      try {
        await refreshSession();
      } catch (refreshError) {
        if (refreshError?.status === 401) sessionExpiredHandler?.();
        return Promise.reject(toApiError(error));
      }
      return api(config);
    }
    return Promise.reject(toApiError(error));
  },
);
