const numberFmt = new Intl.NumberFormat();
const percentFmt = new Intl.NumberFormat(undefined, { style: "percent", maximumFractionDigits: 1 });
const dateTimeFmt = new Intl.DateTimeFormat(undefined, { dateStyle: "medium", timeStyle: "short" });
const dayFmt = new Intl.DateTimeFormat(undefined, { month: "short", day: "numeric" });

/** Formats an integer count with locale grouping; "—" for missing values. */
export function formatNumber(value) {
  return value == null || Number.isNaN(Number(value)) ? "—" : numberFmt.format(value);
}

/** Formats a 0–1 ratio as a percentage; "—" for missing values. */
export function formatPercent(ratio) {
  return ratio == null || Number.isNaN(Number(ratio)) ? "—" : percentFmt.format(ratio);
}

/** Formats an ISO timestamp as a localized date and time; "—" when missing or invalid. */
export function formatDateTime(iso) {
  if (!iso) return "—";
  const d = new Date(iso);
  return Number.isNaN(d.getTime()) ? "—" : dateTimeFmt.format(d);
}

/** Formats an ISO timestamp as a short day label (chart axes). */
export function formatDay(iso) {
  const d = new Date(iso);
  return Number.isNaN(d.getTime()) ? "" : dayFmt.format(d);
}

/** Formats a 0–1 score with two decimals. */
export function formatScore(score) {
  return score == null ? "—" : Number(score).toFixed(2);
}

/** `yyyy-mm-dd` for a Date in local time (value format of `<input type="date">`). */
export function toDateInputValue(date) {
  const pad = (n) => String(n).padStart(2, "0");
  return `${date.getFullYear()}-${pad(date.getMonth() + 1)}-${pad(date.getDate())}`;
}

/**
 * Converts inclusive local `yyyy-mm-dd` dates into the API's half-open ISO window `[from, to)`.
 * @returns {{ from?: string, to?: string }}
 */
export function dateRangeToIso(fromDate, toDate) {
  const out = {};
  if (fromDate) out.from = new Date(`${fromDate}T00:00:00`).toISOString();
  if (toDate) {
    const end = new Date(`${toDate}T00:00:00`);
    end.setDate(end.getDate() + 1);
    out.to = end.toISOString();
  }
  return out;
}

/** Returns `{ from, to }` date-input values for the last `days` days, ending today. */
export function lastNDays(days) {
  const to = new Date();
  const from = new Date();
  from.setDate(from.getDate() - (days - 1));
  return { from: toDateInputValue(from), to: toDateInputValue(to) };
}

/** Turns a user-agent string into a short "Browser on OS" label. */
export function describeUserAgent(ua) {
  if (!ua) return "Unknown device";
  const browser = /Edg\//.test(ua) ? "Edge" : /Firefox\//.test(ua) ? "Firefox" : /Chrome\//.test(ua) ? "Chrome"
    : /Safari\//.test(ua) ? "Safari" : null;
  const os = /Windows/.test(ua) ? "Windows" : /Android/.test(ua) ? "Android" : /iPhone|iPad/.test(ua) ? "iOS"
    : /Mac OS X/.test(ua) ? "macOS" : /Linux/.test(ua) ? "Linux" : null;
  if (browser && os) return `${browser} on ${os}`;
  return browser ?? os ?? ua.slice(0, 60);
}

/** Human label for a moderation queue reason code. */
export function reasonLabel(reason) {
  switch (reason) {
    case "spam_check_unavailable":
      return "Spam check unavailable";
    case "spam_score_uncertain":
      return "Uncertain spam score";
    default:
      return reason ? reason.replaceAll("_", " ") : "—";
  }
}
