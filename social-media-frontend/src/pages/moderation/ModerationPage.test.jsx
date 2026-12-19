import { describe, expect, it } from "vitest";
import { screen, waitFor } from "@testing-library/react";
import userEvent from "@testing-library/user-event";
import { http } from "msw";
import { fail, makeQueueItem, ok, paged, server } from "@/test/server";
import { renderApp } from "@/test/render";

function queueWith(items) {
  server.use(http.get("*/api/moderation/queue", ({ request }) => {
    const status = new URL(request.url).searchParams.get("status");
    return ok(paged(status === "pending" ? items() : []));
  }));
}

describe("ModerationPage", () => {
  it("approves with a note and removes the item optimistically", async () => {
    let remaining = [makeQueueItem()];
    queueWith(() => remaining);
    let body;
    let release;
    server.use(
      http.patch("*/api/moderation/queue/1", async ({ request }) => {
        body = await request.json();
        await new Promise((r) => { release = r; });
        remaining = [];
        return ok(makeQueueItem({ status: "approved", note: body.note }));
      }),
    );
    renderApp("/moderation");
    await userEvent.type(await screen.findByLabelText(/note/i), "Looks legit");
    await userEvent.click(screen.getByRole("button", { name: /approve comment by maybe_spam/i }));
    // Optimistic: gone before the server answers.
    await waitFor(() => expect(screen.queryByText("Check my profile for deals")).not.toBeInTheDocument());
    await waitFor(() => expect(body).toEqual({ decision: "approve", note: "Looks legit" }));
    release();
    expect(await screen.findByText("Comment approved")).toBeInTheDocument();
    expect(await screen.findByText("All caught up")).toBeInTheDocument();
  });

  it("guards against double submit: two fast clicks send one PATCH", async () => {
    queueWith(() => [makeQueueItem()]);
    let patches = 0;
    server.use(
      http.patch("*/api/moderation/queue/1", async () => {
        patches += 1;
        await new Promise((r) => setTimeout(r, 50));
        return ok(makeQueueItem({ status: "rejected" }));
      }),
    );
    renderApp("/moderation");
    const reject = await screen.findByRole("button", { name: /reject comment by maybe_spam/i });
    const user = userEvent.setup();
    await user.dblClick(reject);
    await waitFor(() => expect(patches).toBe(1));
    await new Promise((r) => setTimeout(r, 100));
    expect(patches).toBe(1);
  });

  it("rolls back the optimistic update and shows an error when the PATCH fails", async () => {
    queueWith(() => [makeQueueItem()]);
    server.use(http.patch("*/api/moderation/queue/1", () => fail(500, "boom")));
    renderApp("/moderation");
    await userEvent.click(await screen.findByRole("button", { name: /reject comment by maybe_spam/i }));
    expect(await screen.findByText(/something went wrong/i)).toBeInTheDocument();
    expect(await screen.findByText("Check my profile for deals")).toBeInTheDocument();
    expect(screen.getByRole("button", { name: /reject comment by maybe_spam/i })).toBeEnabled();
  });

  it("switches tabs and requests that status", async () => {
    const statuses = [];
    server.use(http.get("*/api/moderation/queue", ({ request }) => {
      statuses.push(new URL(request.url).searchParams.get("status"));
      return ok(paged([]));
    }));
    renderApp("/moderation");
    await screen.findByText("All caught up");
    await userEvent.click(screen.getByRole("tab", { name: /rejected/i }));
    await waitFor(() => expect(statuses).toContain("rejected"));
    expect(screen.getByRole("tab", { name: /rejected/i })).toHaveAttribute("aria-selected", "true");
  });
});
