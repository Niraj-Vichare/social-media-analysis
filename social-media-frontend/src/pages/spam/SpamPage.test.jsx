import { describe, expect, it } from "vitest";
import { screen, waitFor } from "@testing-library/react";
import userEvent from "@testing-library/user-event";
import { http } from "msw";
import { fail, makeComment, ok, paged, server } from "@/test/server";
import { renderApp } from "@/test/render";

const spam = makeComment({ commentId: "s/1", username: "win_iphone", text: "Win a free iPhone", isSpam: true, spamScore: 0.93, degraded: true });

describe("SpamPage", () => {
  it("'Not spam' approves the comment and refreshes the feed", async () => {
    let items = [spam];
    let decided;
    server.use(
      http.get("*/api/spam/feed", () => ok(paged(items))),
      http.patch("*/api/comments/:id/moderation", async ({ params, request }) => {
        decided = { id: params.id, ...(await request.json()) };
        items = [];
        return ok({ ...spam, moderationStatus: "approved" });
      }),
    );
    renderApp("/spam");
    expect(await screen.findByText("Win a free iPhone")).toBeInTheDocument();
    expect(screen.getByText("0.93")).toBeInTheDocument();
    expect(screen.getByText("Degraded")).toBeInTheDocument();

    await userEvent.click(screen.getByRole("button", { name: "Not spam comment by win_iphone" }));

    expect(await screen.findByText("Marked as not spam")).toBeInTheDocument();
    expect(decided).toEqual({ id: "s/1", decision: "approve" });
    expect(await screen.findByText("No spam detected")).toBeInTheDocument();
  });

  it("keeps the comment and explains a failed decision", async () => {
    server.use(
      http.get("*/api/spam/feed", () => ok(paged([spam]))),
      http.patch("*/api/comments/:id/moderation", () => fail(404, "Comment not found.")),
    );
    renderApp("/spam");
    await userEvent.click(await screen.findByRole("button", { name: "Confirm spam comment by win_iphone" }));
    expect(await screen.findByText("Comment not found.")).toBeInTheDocument();
    expect(screen.getByText("Win a free iPhone")).toBeInTheDocument();
  });

  it("pages through the URL and treats a broken page number as page 1", async () => {
    const pages = [];
    server.use(http.get("*/api/spam/feed", ({ request }) => {
      const page = Number(new URL(request.url).searchParams.get("page"));
      pages.push(page);
      return ok(paged([spam], { page, totalCount: 45 }));
    }));
    renderApp("/spam?page=abc");
    expect(await screen.findByText(/page 1 of 3 · 45 total/i)).toBeInTheDocument();
    await userEvent.click(screen.getByRole("button", { name: /next/i }));
    expect(await screen.findByText(/page 2 of 3/i)).toBeInTheDocument();
    await waitFor(() => expect(screen.getByTestId("location")).toHaveTextContent("/spam?page=2"));
    expect(pages).toEqual([1, 2]);
  });

  it("shows an error panel when the feed fails", async () => {
    server.use(http.get("*/api/spam/feed", () => fail(503, "Service unavailable")));
    renderApp("/spam");
    expect(await screen.findByRole("alert")).toHaveTextContent("Couldn't load the spam feed");
  });
});
