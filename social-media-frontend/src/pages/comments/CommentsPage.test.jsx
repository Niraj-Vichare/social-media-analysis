import { describe, expect, it } from "vitest";
import { screen, waitFor, within } from "@testing-library/react";
import userEvent from "@testing-library/user-event";
import { http } from "msw";
import { fail, makeComment, ok, paged, server, TRACE_ID } from "@/test/server";
import { renderApp } from "@/test/render";

/** Records the query string of every GET /api/comments. */
function recordCommentRequests(respond = () => ok(paged([makeComment()], { totalCount: 45 }))) {
  const calls = [];
  server.use(
    http.get("*/api/comments", ({ request }) => {
      const params = new URL(request.url).searchParams;
      calls.push(params);
      return respond(params);
    }),
  );
  return calls;
}

describe("CommentsPage", () => {
  it("sends default paging and sort params", async () => {
    const calls = recordCommentRequests();
    renderApp("/comments");
    expect(await screen.findByText("Love this place!")).toBeInTheDocument();
    const p = calls.at(-1);
    expect(p.get("page")).toBe("1");
    expect(p.get("pageSize")).toBe("20");
    expect(p.get("sort")).toBe("createdAt");
    expect(p.get("order")).toBe("desc");
    expect(p.has("status")).toBe(false);
  });

  it("maps filters to query params and resets to page 1", async () => {
    const calls = recordCommentRequests();
    renderApp("/comments?page=2");
    await screen.findByText("Love this place!");
    expect(calls.at(-1).get("page")).toBe("2");

    await userEvent.selectOptions(screen.getByLabelText("Status"), "rejected");
    await waitFor(() => expect(calls.at(-1).get("status")).toBe("rejected"));
    expect(calls.at(-1).get("page")).toBe("1");

    await userEvent.selectOptions(screen.getByLabelText("Spam"), "true");
    await waitFor(() => expect(calls.at(-1).get("isSpam")).toBe("true"));

    await userEvent.type(screen.getByLabelText("Search"), "giveaway");
    await waitFor(() => expect(calls.at(-1).get("search")).toBe("giveaway"));

    await userEvent.type(screen.getByLabelText("From"), "2026-12-01");
    await waitFor(() => expect(calls.at(-1).get("from")).toBe(new Date("2026-12-01T00:00:00").toISOString()));

    await userEvent.click(screen.getByRole("button", { name: /spam score/i }));
    await waitFor(() => expect(calls.at(-1).get("sort")).toBe("spamScore"));
    expect(screen.getByRole("columnheader", { name: /spam score/i })).toHaveAttribute("aria-sort", "descending");
  });

  it("paginates with the server's totalPages", async () => {
    const calls = recordCommentRequests((p) =>
      ok(paged([makeComment({ commentId: `c${p.get("page")}`, text: `Comment on page ${p.get("page")}` })], { page: Number(p.get("page")), totalCount: 45 })),
    );
    renderApp("/comments");
    expect(await screen.findByText("Comment on page 1")).toBeInTheDocument();
    expect(screen.getByText(/page 1 of 3/i)).toBeInTheDocument();
    await userEvent.click(screen.getByRole("button", { name: /next/i }));
    expect(await screen.findByText("Comment on page 2")).toBeInTheDocument();
    expect(calls.at(-1).get("page")).toBe("2");
    expect(screen.getByRole("button", { name: /previous/i })).toBeEnabled();
  });

  it("shows the demo-producer empty state when there are no comments", async () => {
    renderApp("/comments");
    expect(await screen.findByText(/no comments yet — run the demo producer/i)).toBeInTheDocument();
  });

  it("shows an error with the traceId and retries", async () => {
    let calls = 0;
    server.use(
      http.get("*/api/comments", () => {
        calls += 1;
        return calls === 1 ? fail(503, "Service unavailable") : ok(paged([makeComment()]));
      }),
    );
    renderApp("/comments");
    const alert = await screen.findByRole("alert");
    expect(within(alert).getByText(TRACE_ID)).toBeInTheDocument();
    await userEvent.click(within(alert).getByRole("button", { name: /retry/i }));
    expect(await screen.findByText("Love this place!")).toBeInTheDocument();
  });

  it("expands a row to show signal scores and degraded services", async () => {
    recordCommentRequests(() => ok(paged([makeComment({ degraded: true })])));
    server.use(
      http.get("*/api/comments/c1", () =>
        ok({ ...makeComment({ degraded: true }), signalScores: { KeywordSignal: 0.9, VelocitySignal: 0.1 }, triggeredSignals: ["KeywordSignal"], degradedServices: ["language"] }),
      ),
    );
    renderApp("/comments");
    const toggle = await screen.findByRole("button", { name: /show details for comment by travel_vibes/i });
    await userEvent.click(toggle);
    expect(toggle).toHaveAttribute("aria-expanded", "true");
    expect(await screen.findByText("Keyword")).toBeInTheDocument();
    expect(screen.getByText("Triggered")).toBeInTheDocument();
    expect(screen.getByText("Degraded: language")).toBeInTheDocument();
  });

  it("approves a comment via PATCH /comments/{id}/moderation", async () => {
    recordCommentRequests(() => ok(paged([makeComment()])));
    let body;
    server.use(
      http.patch("*/api/comments/c1/moderation", async ({ request }) => {
        body = await request.json();
        return ok({ ...makeComment({ moderationStatus: "approved" }), signalScores: {}, triggeredSignals: [], degradedServices: [] });
      }),
    );
    renderApp("/comments");
    await userEvent.click(await screen.findByRole("button", { name: /approve comment by travel_vibes/i }));
    await waitFor(() => expect(body).toEqual({ decision: "approve" }));
    expect(await screen.findByText("Comment approved")).toBeInTheDocument();
  });
});
