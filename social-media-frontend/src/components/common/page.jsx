import { ChevronLeft, ChevronRight } from "lucide-react";
import { Button } from "@/components/ui/button";
import { Badge } from "@/components/ui/badge";
import { formatNumber } from "@/lib/format";
import { cn } from "@/lib/utils";

/** Page title block: h1 + description + optional actions (type scale: text-2xl/semibold). */
export function PageHeader({ title, description, actions }) {
  return (
    <div className="flex flex-col gap-3 sm:flex-row sm:items-end sm:justify-between">
      <div className="space-y-1">
        <h1 className="text-2xl font-semibold tracking-tight">{title}</h1>
        {description && <p className="text-sm text-muted-foreground">{description}</p>}
      </div>
      {actions && <div className="flex flex-wrap items-center gap-2">{actions}</div>}
    </div>
  );
}

/**
 * Server-side pagination controls.
 * @param {{ page: number, totalPages: number, totalCount: number, onPageChange: (page: number) => void, disabled?: boolean }} props
 */
export function Pagination({ page, totalPages, totalCount, onPageChange, disabled }) {
  const pages = Math.max(totalPages ?? 1, 1);
  return (
    <nav aria-label="Pagination" className="flex items-center justify-between gap-2 text-sm">
      <p className="text-muted-foreground" aria-live="polite">
        Page {formatNumber(page)} of {formatNumber(pages)} · {formatNumber(totalCount ?? 0)} total
      </p>
      <div className="flex gap-1">
        <Button variant="outline" size="sm" onClick={() => onPageChange(page - 1)} disabled={disabled || page <= 1}>
          <ChevronLeft aria-hidden="true" /> Previous
        </Button>
        <Button variant="outline" size="sm" onClick={() => onPageChange(page + 1)} disabled={disabled || page >= pages}>
          Next <ChevronRight aria-hidden="true" />
        </Button>
      </div>
    </nav>
  );
}

const STATUS_STYLES = {
  pending: "border-warning/40 bg-warning/10 text-warning-foreground",
  approved: "border-success/40 bg-success/10 text-success-foreground",
  rejected: "border-destructive/40 bg-destructive/10 text-destructive",
};

/** Moderation status badge (text label always present; color is secondary). */
export function StatusBadge({ status }) {
  return (
    <Badge variant="outline" className={cn("capitalize", STATUS_STYLES[status])}>
      {status ?? "unknown"}
    </Badge>
  );
}

/** Spam verdict + score, e.g. "Spam 0.91". */
export function SpamBadge({ isSpam, score }) {
  return (
    <Badge variant={isSpam ? "destructive" : "secondary"} className="tabular-nums">
      {isSpam ? "Spam" : "Not spam"} {score != null && <span className="opacity-80">{Number(score).toFixed(2)}</span>}
    </Badge>
  );
}

/** Badge marking a comment whose enrichment ran with a degraded dependency. */
export function DegradedBadge({ services }) {
  const label = services?.length ? `Degraded: ${services.join(", ")}` : "Degraded";
  return (
    <Badge variant="outline" className="border-warning/40 bg-warning/10 text-warning-foreground" title={label}>
      {label}
    </Badge>
  );
}
