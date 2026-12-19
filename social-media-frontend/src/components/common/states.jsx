import { AlertTriangle, Inbox, Loader2, RotateCw } from "lucide-react";
import { Button } from "@/components/ui/button";
import { Skeleton } from "@/components/ui/skeleton";
import { cn } from "@/lib/utils";

/** Centered spinner used while the session is being restored. */
export function FullPageSpinner({ label = "Loading" }) {
  return (
    <div className="flex min-h-svh items-center justify-center" role="status" aria-live="polite">
      <Loader2 className="size-6 animate-spin text-muted-foreground" aria-hidden="true" />
      <span className="sr-only">{label}</span>
    </div>
  );
}

/** Full-page error for a failed session restore (server unreachable / 5xx). */
export function FullPageError({ error, onRetry }) {
  return (
    <div className="flex min-h-svh items-center justify-center p-6">
      <ErrorState error={error} onRetry={onRetry} title="We couldn't reach the server" className="max-w-md" />
    </div>
  );
}

/**
 * Error panel with a retry action and the server traceId (for support).
 * @param {{ error: { message?: string, traceId?: string }|null, onRetry?: Function, title?: string }} props
 */
export function ErrorState({ error, onRetry, title = "Something went wrong", className }) {
  return (
    <div
      role="alert"
      className={cn(
        "flex flex-col items-center gap-3 rounded-xl border border-destructive/30 bg-destructive/5 px-6 py-8 text-center",
        className,
      )}
    >
      <AlertTriangle className="size-6 text-destructive" aria-hidden="true" />
      <div className="space-y-1">
        <p className="font-medium">{title}</p>
        <p className="text-sm text-muted-foreground">{error?.message ?? "Please try again."}</p>
        {error?.traceId && (
          <p className="text-xs text-muted-foreground">
            Trace ID: <code className="rounded bg-muted px-1 py-0.5 font-mono select-all">{error.traceId}</code>
          </p>
        )}
      </div>
      {onRetry && (
        <Button variant="outline" size="sm" onClick={() => onRetry()}>
          <RotateCw aria-hidden="true" /> Retry
        </Button>
      )}
    </div>
  );
}

/** Friendly empty state with an optional action or hint. */
export function EmptyState({ icon: Icon = Inbox, title, description, children, className }) {
  return (
    <div className={cn("flex flex-col items-center gap-2 rounded-xl border border-dashed px-6 py-12 text-center", className)}>
      <Icon className="size-8 text-muted-foreground" aria-hidden="true" />
      <p className="font-medium">{title}</p>
      {description && <p className="max-w-prose text-sm text-muted-foreground">{description}</p>}
      {children}
    </div>
  );
}

/** Empty state shown when the tenant has no comments at all. */
export function NoCommentsYet() {
  return (
    <EmptyState
      title="No comments yet — run the demo producer"
      description="Comments appear here once the pipeline has processed them."
    >
      <code className="mt-2 rounded-md bg-muted px-2 py-1 font-mono text-xs">
        docker compose --profile demo up fake-meta-producer
      </code>
    </EmptyState>
  );
}

/** Row placeholders for tables and lists while data loads. */
export function ListSkeleton({ rows = 6, label = "Loading" }) {
  return (
    <div className="space-y-2" role="status" aria-live="polite">
      <span className="sr-only">{label}</span>
      {Array.from({ length: rows }, (_, i) => (
        <Skeleton key={i} className="h-12 w-full" />
      ))}
    </div>
  );
}
