import { describe, expect, it } from "vitest";
import { languageName, toLabelRows, toLanguageRows } from "./analytics";
import {
  dateRangeToIso, describeUserAgent, formatDateTime, formatDay, formatNumber, formatPercent, formatScore, lastNDays,
  reasonLabel, toDateInputValue,
} from "./format";
import { createQueryClient } from "./query-client";
import { validateDisplayName, validateEmail, validateInstagramConnect, validateNewPassword } from "./validation";

describe("format", () => {
  it("shows a dash instead of NaN or Invalid Date for missing values", () => {
    expect([formatNumber(null), formatNumber("x"), formatPercent(undefined), formatDateTime(null), formatDateTime("nope"), formatScore(null)])
      .toEqual(["—", "—", "—", "—", "—", "—"]);
    expect(formatDay("nope")).toBe("");
  });

  it("keeps zero as a value, not as missing", () => {
    expect([formatNumber(0), formatPercent(0), formatScore(0)]).toEqual(["0", "0%", "0.00"]);
  });

  it("turns inclusive local dates into a half-open window that contains the whole last day", () => {
    const { from, to } = dateRangeToIso("2026-12-01", "2026-12-31");
    expect(new Date(from)).toEqual(new Date(2026, 11, 1));
    expect(new Date(to)).toEqual(new Date(2027, 0, 1));
    expect(dateRangeToIso("", "")).toEqual({});
  });

  it("lastNDays counts today as one of the days", () => {
    const today = toDateInputValue(new Date());
    expect(lastNDays(1)).toEqual({ from: today, to: today });
    const { from, to } = lastNDays(7);
    expect((new Date(to) - new Date(from)) / 86_400_000).toBe(6);
  });

  it.each([
    ["Mozilla/5.0 (Windows NT 10.0; Win64) AppleWebKit/537.36 Chrome/130.0 Safari/537.36 Edg/130.0", "Edge on Windows"],
    ["Mozilla/5.0 (Macintosh; Intel Mac OS X 10_15) AppleWebKit/537.36 Chrome/130.0 Safari/537.36", "Chrome on macOS"],
    ["Mozilla/5.0 (iPhone; CPU iPhone OS 18_0 like Mac OS X) Version/18.0 Safari/604.1", "Safari on iOS"],
    ["Mozilla/5.0 (Linux; Android 14) Chrome/130.0 Mobile Safari/537.36", "Chrome on Android"],
    ["Mozilla/5.0 (X11; Linux x86_64; rv:130.0) Gecko/20100101 Firefox/130.0", "Firefox on Linux"],
    ["curl/8.0", "curl/8.0"],
    [null, "Unknown device"],
  ])("describes %s", (ua, label) => expect(describeUserAgent(ua)).toBe(label));

  it("labels known and future moderation reasons", () => {
    expect(reasonLabel("spam_score_uncertain")).toBe("Uncertain spam score");
    expect(reasonLabel("spam_check_unavailable")).toBe("Spam check unavailable");
    expect(reasonLabel("new_reason")).toBe("new reason");
    expect(reasonLabel(null)).toBe("—");
  });
});

describe("analytics rows", () => {
  it("names languages and falls back to the code for invalid ones", () => {
    expect([languageName("unknown"), languageName(""), languageName("not a code")]).toEqual(["Unknown", "Unknown", "not a code"]);
    expect(toLanguageRows({ languages: [{ code: "en", count: 3 }] })[0]).toMatchObject({ key: "en", count: 3 });
  });

  it("tolerates a missing overview", () => {
    expect(toLanguageRows(undefined)).toEqual([]);
    expect(toLabelRows(null)).toEqual([]);
    expect(toLabelRows({ labels: [{ label: "hate_speech", count: 1 }] })).toEqual([{ key: "hate_speech", label: "hate speech", count: 1 }]);
  });
});

describe("validation (mirrors creator-service)", () => {
  it("email", () => {
    expect(validateEmail(" a@example.com ")).toBeUndefined();
    expect(validateEmail(" ")).toMatch(/required/);
    expect(validateEmail("a@b")).toMatch(/valid email/);
    expect(validateEmail(`${"a".repeat(250)}@example.com`)).toMatch(/at most 254/);
  });

  it("password and display name length boundaries", () => {
    expect([11, 12, 128, 129].map((n) => validateNewPassword("p".repeat(n)) === undefined)).toEqual([false, true, true, false]);
    expect(validateNewPassword("")).toMatch(/required/);
    expect([100, 101].map((n) => validateDisplayName("n".repeat(n)) === undefined)).toEqual([true, false]);
    expect(validateDisplayName("  ")).toMatch(/required/);
  });

  it("reports each invalid Instagram field on its own", () => {
    const now = new Date("2026-12-12T10:00:00Z");
    const valid = { instagramUserId: "123", username: "a.b_c", accessToken: "tok", expiresAt: "2027-01-01T00:00:00Z" };
    expect(validateInstagramConnect(valid, now)).toEqual({});
    const invalid = {
      instagramUserId: "12a", username: "has space", accessToken: "has space", expiresAt: "2026-12-12T10:00:00Z",
    };
    for (const [field, value] of Object.entries(invalid)) {
      expect(Object.keys(validateInstagramConnect({ ...valid, [field]: value }, now))).toEqual([field]);
    }
    for (const expiresAt of ["", "nope", "2027-12-13T10:00:00Z"]) {
      expect(validateInstagramConnect({ ...valid, expiresAt }, now)).toHaveProperty("expiresAt");
    }
  });
});

describe("query client", () => {
  it("retries network and server errors once, client errors never", () => {
    const { retry } = createQueryClient().getDefaultOptions().queries;
    expect([retry(0, { status: 500 }), retry(0, {}), retry(1, { status: 500 })]).toEqual([true, true, false]);
    expect([retry(0, { status: 400 }), retry(0, { status: 404 }), retry(0, { status: 429 })]).toEqual([false, false, false]);
  });
});
