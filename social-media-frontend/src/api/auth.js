import { api, CSRF_HEADER, setAccessToken, unwrap } from "./client";

/**
 * POST /auth/login. On success stores the access token in memory (the server sets the HttpOnly refresh cookie).
 * @param {{ email: string, password: string }} credentials
 * @returns {Promise<{ accessToken: string, expiresIn: number, creator: object }>}
 * @throws {import("./client").ApiError} 401 generic failure, 400 field errors, 429 with retryAfter.
 */
export async function login(credentials) {
  const data = unwrap(await api.post("/auth/login", credentials, { skipAuthRefresh: true }));
  setAccessToken(data?.accessToken);
  return data;
}

/**
 * POST /auth/register. Creates the account but does not sign in.
 * @param {{ email: string, password: string, displayName: string }} body
 * @returns {Promise<{ creator: object }>}
 */
export async function register(body) {
  return unwrap(await api.post("/auth/register", body, { skipAuthRefresh: true }));
}

/** POST /auth/logout (cookie + CSRF header). Always clears the in-memory token, even if the call fails. */
export async function logout() {
  try {
    await api.post("/auth/logout", null, { headers: CSRF_HEADER, skipAuthRefresh: true });
  } finally {
    setAccessToken(null);
  }
}

/**
 * POST /auth/logout-all (bearer + CSRF header): revokes every session of the creator, then clears the local token.
 * On failure the local session is kept and the error is rethrown, so the user knows other devices are still signed in.
 */
export async function logoutAll() {
  await api.post("/auth/logout-all", null, { headers: CSRF_HEADER });
  setAccessToken(null);
}
