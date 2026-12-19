/** In-app paths a user may be sent back to after signing in (allow-list; prevents open redirects). */
export const RETURN_TO_ALLOW_LIST = ["/", "/comments", "/moderation", "/spam", "/analytics", "/settings"];

/**
 * Returns `value` if it is a same-origin path whose pathname is on the allow-list, else "/".
 * Rejects absolute URLs, protocol-relative (`//evil`), backslash tricks and unknown paths.
 * @param {string|null|undefined} value raw `returnTo` query value
 * @returns {string}
 */
export function safeReturnTo(value) {
  if (typeof value !== "string" || !value.startsWith("/") || value.startsWith("//") || value.includes("\\")) {
    return "/";
  }
  try {
    const base = window.location.origin;
    const url = new URL(value, base);
    if (url.origin !== base || !RETURN_TO_ALLOW_LIST.includes(url.pathname)) return "/";
    return url.pathname + url.search;
  } catch {
    return "/";
  }
}

/** Builds `/login?returnTo=…` for the given in-app location (omitted when it would just be "/"). */
export function loginPathFor(pathname, search = "") {
  const target = safeReturnTo(pathname + search);
  return target === "/" ? "/login" : `/login?returnTo=${encodeURIComponent(target)}`;
}
