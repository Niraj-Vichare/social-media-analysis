import { api, unwrap } from "./client";

/**
 * GET /me — the signed-in creator's profile.
 * @returns {Promise<{ creatorId: number, email: string, displayName: string, createdAt: string,
 *   instagram: { connected: boolean, username: string|null, tokenStatus: string|null } }>}
 */
export async function getProfile({ signal } = {}) {
  return unwrap(await api.get("/me", { signal }));
}

/** PATCH /me `{ displayName }` → updated profile. */
export async function updateProfile(displayName) {
  return unwrap(await api.patch("/me", { displayName }));
}

/** POST /me/password → 204. The server revokes every other session. */
export async function changePassword({ currentPassword, newPassword }) {
  await api.post("/me/password", { currentPassword, newPassword });
}

/**
 * GET /me/sessions.
 * @returns {Promise<Array<{ sessionId: string, createdAt: string, lastUsedAt: string, userAgent: string|null, current: boolean }>>}
 */
export async function listSessions({ signal } = {}) {
  return unwrap(await api.get("/me/sessions", { signal })) ?? [];
}

/** DELETE /me/sessions/{sessionId} → 204 (own sessions only; others 404). */
export async function revokeSession(sessionId) {
  await api.delete(`/me/sessions/${encodeURIComponent(sessionId)}`);
}

/**
 * POST /creator/instagram — manual/demo connect (real Meta OAuth is out of scope).
 * @param {{ instagramUserId: string, username: string, accessToken: string, expiresAt: string }} body
 * @returns {Promise<object>} the updated profile.
 */
export async function connectInstagram(body) {
  return unwrap(await api.post("/creator/instagram", body));
}

/** DELETE /creator/instagram → 204. */
export async function disconnectInstagram() {
  await api.delete("/creator/instagram");
}
