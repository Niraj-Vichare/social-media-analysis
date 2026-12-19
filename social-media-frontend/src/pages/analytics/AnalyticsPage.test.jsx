import { describe, expect, it } from "vitest";
import { fireEvent, screen, waitFor, within } from "@testing-library/react";
import userEvent from "@testing-library/user-event";
import { http } from "msw";
import { emptyOverview, fail, ok, server, TRACE_ID } from "@/test/server";
import { renderApp } from "@/test/render";
import { dateRangeToIso, lastNDays } from "@/lib/format";

const overview = {
  ...emptyOverview, totalComments: 1200, spamComments: 300, spamRate: 0.25, pendingModeration: 2, approved: 5, rejected: 3, degradedCount: 4,
  languages: [{ code: "en", count: 900 }, { code: "hi", count: 300 }],
  labels: [{ label: "hate_speech", count: 12 }],
};
const series = [{ bucket: "2026-12-10T12:00:00Z", total: 70, spam: 7 }];

/** Serves the overview and records every requested window. */
function trackWindows() {
  const windows = [];
  server.use(
    http.get("*/api/analytics/overview", ({ request }) => {
      const q = new URL(request.url).searchParams;
      windows.push({ from: q.get("from"), to: q.get("to") });
      return ok(overview);
    }),
    http.get("*/api/analytics/timeseries", () => ok(series)),
  );
  return windows;
}

describe("AnalyticsPage", () => {
  it("shows totals, breakdowns and the chart data as a table", async () => {
    trackWindows();
    renderApp("/analytics");
    const summary = await screen.findByRole("region", { name: "Summary" });
    expect(within(summary).getByText("1,200")).toBeInTheDocument();
    expect(within(summary).getByText("25% of total")).toBeInTheDocument();
    expect(screen.getByText("hate speech")).toBeInTheDocument();
    expect(screen.getByText("900 · 75%")).toBeInTheDocument();
    expect(screen.getByText("5 · 50%")).toBeInTheDocument(); // approved share of 10 moderated comments
    const table = await screen.findByRole("table", { name: "Comments vs spam", hidden: true });
    expect(within(table).getByRole("row", { name: /70 7/, hidden: true })).toBeInTheDocument();
  });

  it("requests the chosen preset window", async () => {
    const windows = trackWindows();
    renderApp("/analytics");
    await screen.findByRole("region", { name: "Summary" });
    await userEvent.click(screen.getByRole("button", { name: "7d" }));
    const week = lastNDays(7);
    await waitFor(() => expect(windows.at(-1)).toEqual(dateRangeToIso(week.from, week.to)));
    expect(screen.getByRole("button", { name: "7d" })).toHaveAttribute("aria-pressed", "true");
  });

  it("asks for days in the browser's time zone, matching the dates the user picks", async () => {
    let timeZone;
    server.use(http.get("*/api/analytics/timeseries", ({ request }) => {
      timeZone = new URL(request.url).searchParams.get("timeZone");
      return ok(series);
    }));
    renderApp("/analytics");
    await waitFor(() => expect(timeZone).toBe(Intl.DateTimeFormat().resolvedOptions().timeZone));
  });

  it("explains an invalid range, keeps the last result and sends no request", async () => {
    const windows = trackWindows();
    renderApp("/analytics");
    await screen.findByRole("region", { name: "Summary" });
    const before = windows.length;
    const from = screen.getByLabelText("From");
    for (const [value, message] of [["2020-01-01", /at most 366 days/], ["2999-01-01", /on or before/], ["", /choose both/i]]) {
      fireEvent.change(from, { target: { value } });
      expect(await screen.findByRole("alert")).toHaveTextContent(message);
    }
    expect(screen.getByText("1,200")).toBeInTheDocument();
    expect(windows).toHaveLength(before);
  });

  it("shows the trace id on an error and recovers on retry", async () => {
    server.use(http.get("*/api/analytics/overview", () => fail(500, "Something broke"), { once: true }));
    renderApp("/analytics");
    const alert = await screen.findByRole("alert");
    expect(alert).toHaveTextContent("Couldn't load analytics");
    expect(alert).toHaveTextContent(TRACE_ID);
    await userEvent.click(within(alert).getByRole("button", { name: /retry/i }));
    expect(await screen.findByText(/no comments yet/i)).toBeInTheDocument();
  });
});
