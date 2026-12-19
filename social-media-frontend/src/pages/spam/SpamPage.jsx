import { useSearchParams } from "react-router";
import { toast } from "sonner";
import { ShieldCheck } from "lucide-react";
import { Card, CardContent } from "@/components/ui/card";
import { DegradedBadge, PageHeader, Pagination, SpamBadge, StatusBadge } from "@/components/common/page";
import { EmptyState, ErrorState, ListSkeleton } from "@/components/common/states";
import { DecisionButtons } from "@/components/common/decision-buttons";
import { useCommentDecision, useSpamFeed } from "@/hooks/use-comment-data";
import { usePendingGuard } from "@/hooks/use-pending-guard";
import { formatDateTime } from "@/lib/format";

const PAGE_SIZE = 20;

/**
 * Comments automatically flagged as spam. "Not spam" approves the comment, reversing the automatic flag (D5);
 * "Confirm spam" rejects it.
 */
export default function SpamPage() {
  const [sp, setSp] = useSearchParams();
  const page = Math.max(1, Number.parseInt(sp.get("page") ?? "1", 10) || 1);
  const query = useSpamFeed({ page, pageSize: PAGE_SIZE });
  const decision = useCommentDecision();
  const guard = usePendingGuard();

  const decide = (c, d) =>
    guard.run(c.commentId, async () => {
      try {
        await decision.mutateAsync({ commentId: c.commentId, decision: d });
        toast.success(d === "approve" ? "Marked as not spam" : "Spam confirmed");
      } catch (err) {
        toast.error(err?.message ?? "Couldn't save the decision", { description: err?.traceId && `Trace ID: ${err.traceId}` });
      }
    });

  const data = query.data;
  return (
    <>
      <PageHeader title="Spam feed" description="Comments the spam model flagged. Approve any that are legitimate." />
      <section aria-label="Flagged comments" aria-busy={query.isFetching}>
        {query.isPending ? (
          <ListSkeleton label="Loading spam feed" />
        ) : query.isError ? (
          <ErrorState error={query.error} onRetry={query.refetch} title="Couldn't load the spam feed" />
        ) : data.items.length === 0 ? (
          <EmptyState icon={ShieldCheck} title="No spam detected" description="Flagged comments will appear here." />
        ) : (
          <div className="space-y-3">
            <ul className="space-y-3">
              {data.items.map((c) => (
                <li key={c.commentId}>
                  <Card size="sm">
                    <CardContent className="flex flex-col gap-3 md:flex-row md:items-start md:justify-between">
                      <div className="min-w-0 space-y-1.5">
                        <div className="flex flex-wrap items-center gap-2 text-sm">
                          <span className="font-medium">@{c.username}</span>
                          <SpamBadge isSpam={c.isSpam} score={c.spamScore} />
                          <StatusBadge status={c.moderationStatus} />
                          {c.degraded && <DegradedBadge />}
                        </div>
                        <p className="text-sm break-words whitespace-pre-wrap">{c.text}</p>
                        <p className="text-xs text-muted-foreground">
                          {formatDateTime(c.createdAt)} · {c.language} · {c.contentLabel}
                        </p>
                      </div>
                      <DecisionButtons
                        status={c.moderationStatus}
                        pending={guard.isPending(c.commentId)}
                        subject={`comment by ${c.username}`}
                        approveLabel="Not spam"
                        rejectLabel="Confirm spam"
                        onDecide={(d) => decide(c, d)}
                      />
                    </CardContent>
                  </Card>
                </li>
              ))}
            </ul>
            <Pagination
              page={data.page}
              totalPages={data.totalPages}
              totalCount={data.totalCount}
              disabled={query.isFetching}
              onPageChange={(p) => setSp(p > 1 ? { page: String(p) } : {}, { replace: true })}
            />
          </div>
        )}
      </section>
    </>
  );
}
