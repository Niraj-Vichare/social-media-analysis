import { useState } from "react";
import { useSearchParams } from "react-router";
import { toast } from "sonner";
import { CheckCircle2 } from "lucide-react";
import { Card, CardContent } from "@/components/ui/card";
import { Badge } from "@/components/ui/badge";
import { Label } from "@/components/ui/label";
import { Textarea } from "@/components/ui/textarea";
import { Tabs, TabsList, TabsTrigger } from "@/components/ui/tabs";
import { PageHeader, Pagination, SpamBadge, StatusBadge } from "@/components/common/page";
import { EmptyState, ErrorState, ListSkeleton } from "@/components/common/states";
import { DecisionButtons } from "@/components/common/decision-buttons";
import { useModerationQueue, useQueueDecision } from "@/hooks/use-comment-data";
import { usePendingGuard } from "@/hooks/use-pending-guard";
import { formatDateTime, reasonLabel } from "@/lib/format";
import { NOTE_MAX } from "@/lib/validation";

const PAGE_SIZE = 20;
const STATUSES = ["pending", "approved", "rejected"];
const EMPTY_TEXT = {
  pending: "Nothing waiting for review. Uncertain or unchecked comments will show up here.",
  approved: "No approved items yet.",
  rejected: "No rejected items yet.",
};

/**
 * Moderation queue with status tabs. Decisions (with an optional note, ≤ 500 chars) are applied optimistically
 * and rolled back if the server rejects them; each item has a double-submit guard.
 */
export default function ModerationPage() {
  const [sp, setSp] = useSearchParams();
  const status = STATUSES.includes(sp.get("status")) ? sp.get("status") : "pending";
  const page = Math.max(1, Number.parseInt(sp.get("page") ?? "1", 10) || 1);
  const view = { status, page, pageSize: PAGE_SIZE };
  const query = useModerationQueue(view);
  const decision = useQueueDecision(view);
  const guard = usePendingGuard();
  const [notes, setNotes] = useState({});

  const setView = (next) =>
    setSp(
      (prev) => {
        const p = new URLSearchParams(prev);
        if (next.status) p.set("status", next.status);
        if (next.page && next.page > 1) p.set("page", String(next.page));
        else p.delete("page");
        return p;
      },
      { replace: true },
    );

  const decide = (item, d) =>
    guard.run(item.queueId, async () => {
      const note = notes[item.queueId];
      try {
        await decision.mutateAsync({ queueId: item.queueId, decision: d, note });
        setNotes((n) => {
          const next = { ...n };
          delete next[item.queueId];
          return next;
        });
        toast.success(d === "approve" ? "Comment approved" : "Comment rejected");
      } catch (err) {
        toast.error(err?.message ?? "Couldn't save the decision", {
          description: err?.traceId ? `Changes were rolled back. Trace ID: ${err.traceId}` : "Changes were rolled back.",
        });
      }
    });

  const data = query.data;

  return (
    <>
      <PageHeader
        title="Moderation queue"
        description="Comments routed for human review: uncertain spam scores or an unavailable spam check."
      />
      <Tabs value={status} onValueChange={(v) => setView({ status: v, page: 1 })}>
        <TabsList aria-label="Queue status">
          {STATUSES.map((s) => (
            <TabsTrigger key={s} value={s} className="capitalize">
              {s}
            </TabsTrigger>
          ))}
        </TabsList>
      </Tabs>

      <section aria-label={`${status} items`} aria-busy={query.isFetching}>
        {query.isPending ? (
          <ListSkeleton label="Loading queue" />
        ) : query.isError ? (
          <ErrorState error={query.error} onRetry={query.refetch} title="Couldn't load the queue" />
        ) : data.items.length === 0 ? (
          <EmptyState icon={CheckCircle2} title={status === "pending" ? "All caught up" : "Nothing here"} description={EMPTY_TEXT[status]} />
        ) : (
          <div className="space-y-3">
            <ul className="space-y-3">
              {data.items.map((item) => {
                const noteId = `note-${item.queueId}`;
                const note = notes[item.queueId] ?? "";
                const pending = guard.isPending(item.queueId);
                return (
                  <li key={item.queueId}>
                    <Card size="sm">
                      <CardContent className="grid gap-3 md:grid-cols-[1fr_auto]">
                        <div className="min-w-0 space-y-2">
                          <div className="flex flex-wrap items-center gap-2 text-sm">
                            <span className="font-medium">@{item.username}</span>
                            <Badge variant="outline">{reasonLabel(item.reason)}</Badge>
                            <SpamBadge isSpam={item.isSpam} score={item.spamScore} />
                            <StatusBadge status={item.status} />
                          </div>
                          <p className="text-sm break-words whitespace-pre-wrap">{item.text}</p>
                          <p className="text-xs text-muted-foreground">
                            Commented {formatDateTime(item.commentCreatedAt)}
                            {item.reviewedAt && ` · Reviewed ${formatDateTime(item.reviewedAt)}`}
                          </p>
                          {item.note && (
                            <p className="text-xs text-muted-foreground">
                              <span className="font-medium">Note:</span> {item.note}
                            </p>
                          )}
                        </div>
                        <div className="grid content-start gap-2 md:w-64">
                          <Label htmlFor={noteId} className="text-xs">
                            Note (optional)
                          </Label>
                          <Textarea
                            id={noteId}
                            rows={2}
                            maxLength={NOTE_MAX}
                            value={note}
                            disabled={pending}
                            onChange={(e) => setNotes((n) => ({ ...n, [item.queueId]: e.target.value }))}
                          />
                          <DecisionButtons
                            status={item.status}
                            pending={pending}
                            subject={`comment by ${item.username}`}
                            onDecide={(d) => decide(item, d)}
                          />
                        </div>
                      </CardContent>
                    </Card>
                  </li>
                );
              })}
            </ul>
            <Pagination
              page={data.page}
              totalPages={data.totalPages}
              totalCount={data.totalCount}
              disabled={query.isFetching}
              onPageChange={(p) => setView({ status, page: p })}
            />
          </div>
        )}
      </section>
    </>
  );
}
