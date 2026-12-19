import { Badge } from "@/components/ui/badge";
import { Skeleton } from "@/components/ui/skeleton";
import { ErrorState } from "./states";
import { DegradedBadge } from "./page";
import { useCommentDetail } from "@/hooks/use-comment-data";
import { formatDateTime, formatPercent, formatScore } from "@/lib/format";

/** Expanded detail for one comment: full text, signal scores, triggered signals and degraded services. */
export function CommentDetail({ commentId }) {
  const { data, isPending, isError, error, refetch } = useCommentDetail(commentId);
  if (isPending) return <Skeleton className="h-32 w-full" />;
  if (isError) return <ErrorState error={error} onRetry={refetch} title="Couldn't load comment details" />;

  const signals = Object.entries(data.signalScores ?? {}).sort((a, b) => b[1] - a[1]);
  return (
    <div className="grid gap-4 md:grid-cols-2">
      <div className="space-y-2">
        <h3 className="text-sm font-semibold">Comment</h3>
        <p className="text-sm break-words whitespace-pre-wrap">{data.text}</p>
        <dl className="grid grid-cols-[auto_1fr] gap-x-3 gap-y-1 text-xs text-muted-foreground">
          <dt>Post</dt>
          <dd className="font-mono">{data.postId}</dd>
          <dt>Created</dt>
          <dd>{formatDateTime(data.createdAt)}</dd>
          <dt>Language</dt>
          <dd>
            {data.language} ({formatPercent(data.languageConfidence)})
          </dd>
          <dt>Content</dt>
          <dd>
            {data.contentLabel} ({formatPercent(data.contentConfidence)}, {data.contentTier})
          </dd>
        </dl>
        {data.degradedServices?.length > 0 && <DegradedBadge services={data.degradedServices} />}
      </div>
      <div className="space-y-2">
        <h3 className="text-sm font-semibold">Spam signals</h3>
        {signals.length === 0 ? (
          <p className="text-sm text-muted-foreground">No signal scores recorded.</p>
        ) : (
          <ul className="space-y-2">
            {signals.map(([name, score]) => {
              const triggered = data.triggeredSignals?.includes(name);
              return (
                <li key={name} className="grid gap-1">
                  <div className="flex items-center justify-between gap-2 text-xs">
                    <span className="font-medium">
                      {name.replace(/Signal$/, "")}
                      {triggered && (
                        <Badge variant="destructive" className="ml-2">
                          Triggered
                        </Badge>
                      )}
                    </span>
                    <span className="tabular-nums text-muted-foreground">{formatScore(score)}</span>
                  </div>
                  <div className="h-1.5 rounded-full bg-muted" aria-hidden="true">
                    <div
                      className={triggered ? "h-1.5 rounded-full bg-destructive" : "h-1.5 rounded-full bg-chart-1"}
                      style={{ width: `${Math.min(100, Math.max(0, score * 100))}%` }}
                    />
                  </div>
                </li>
              );
            })}
          </ul>
        )}
      </div>
    </div>
  );
}
