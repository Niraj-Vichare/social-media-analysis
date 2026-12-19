import { describe, expect, it } from "vitest";
import { screen, waitFor, within } from "@testing-library/react";
import userEvent from "@testing-library/user-event";
import { http } from "msw";
import { emptyOverview, fail, ok, server } from "@/test/server";
import { renderApp } from "@/test/render";

describe("Dashboard", () => {
  it("shows the key metrics of a tenant with data", async () => {
    server.use(http.get("*/api/analytics/overview", () => ok({
      ...emptyOverview, totalComments: 40, spamComments: 10, spamRate: 0.25, pendingModeration: 3, degradedCount: 1,
      languages: [{ code: "en", count: 40 }], labels: [{ label: "question", count: 40 }],
    })));
    renderApp("/");
    const metrics = await screen.findByRole("region", { name: "Key metrics" });
    expect(within(metrics).getByText("25%")).toBeInTheDocument();
    expect(within(metrics).getByText("10 flagged")).toBeInTheDocument();
    expect(screen.getByRole("heading", { name: "Welcome back, Ava Creator" })).toBeInTheDocument();
    expect(screen.getByText("question")).toBeInTheDocument();
  });

  it("a failing chart does not hide the metrics", async () => {
    server.use(
      http.get("*/api/analytics/overview", () => ok({ ...emptyOverview, totalComments: 5 })),
      http.get("*/api/analytics/timeseries", () => fail(500, "boom")),
    );
    renderApp("/");
    expect(await screen.findByRole("region", { name: "Key metrics" })).toBeInTheDocument();
    expect(await screen.findByRole("alert")).toHaveTextContent("Couldn't load the time series");
  });
});

describe("Routes", () => {
  it("unknown paths show a 404 inside the app with a way back", async () => {
    renderApp("/does-not-exist");
    expect(await screen.findByText("Page not found")).toBeInTheDocument();
    await userEvent.click(screen.getByRole("link", { name: /back to dashboard/i }));
    expect(await screen.findByRole("heading", { name: /welcome back/i })).toBeInTheDocument();
  });

  it("the old /analysis path redirects to /analytics", async () => {
    renderApp("/analysis");
    expect(await screen.findByRole("heading", { name: "Analytics" })).toBeInTheDocument();
    expect(screen.getByTestId("location")).toHaveTextContent("/analytics");
  });
});

describe("Theme", () => {
  it("is restored, cycles, applies to the document and is persisted", async () => {
    window.localStorage.setItem("sma-theme", "light");
    renderApp("/settings");
    await userEvent.click(await screen.findByRole("button", { name: "Theme: light. Switch to dark" }));
    await waitFor(() => expect(document.documentElement).toHaveClass("dark"));
    expect(window.localStorage.getItem("sma-theme")).toBe("dark");
    expect(screen.getByRole("button", { name: "Theme: dark. Switch to system" })).toBeInTheDocument();
  });

  it("ignores an unknown stored value", async () => {
    window.localStorage.setItem("sma-theme", "purple");
    renderApp("/settings");
    expect(await screen.findByRole("button", { name: /^Theme: system/ })).toBeInTheDocument();
  });
});
