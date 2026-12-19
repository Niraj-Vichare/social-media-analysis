const languageNames = typeof Intl.DisplayNames === "function" ? new Intl.DisplayNames(undefined, { type: "language" }) : null;

/** Human name for a language code (falls back to the code). */
export function languageName(code) {
  if (!code || code === "unknown") return "Unknown";
  try {
    return languageNames?.of(code) ?? code;
  } catch {
    return code;
  }
}

/** Overview → breakdown rows. */
export function toLanguageRows(overview) {
  return (overview?.languages ?? []).map((l) => ({ key: l.code, label: `${languageName(l.code)} (${l.code})`, count: l.count }));
}

/** Overview → breakdown rows. */
export function toLabelRows(overview) {
  return (overview?.labels ?? []).map((l) => ({ key: l.label, label: l.label.replaceAll("_", " "), count: l.count }));
}
