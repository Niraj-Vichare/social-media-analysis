import { useMemo, useState } from "react";
import { PageHeader } from "@/components/common/page";
import { DateRangePicker } from "@/components/common/date-range-picker";
import { ErrorState, NoCommentsYet } from "@/components/common/states";
import { BreakdownCard, KpiCard, KpiSkeleton, VolumeChart } from "@/components/common/analytics-visuals";
import { Skeleton } from "@/components/ui/skeleton";
import { useAnalyticsOverview, useAnalyticsTimeseries } from "@/hooks/use-comment-data";
import { toLabelRows, toLanguageRows } from "@/lib/analytics";
import { dateRangeToIso, formatNumber, formatPercent, lastNDays } from "@/lib/format";

const MAX_WINDOW_DAYS = 366;

/** Validates an inclusive date range against the server rules (from < to, ≤ 366 days). */
function rangeError({ from, to }) {
  if (!from || !to) return "Choose both dates.";
  const days = (new Date(to) - new Date(from)) / 86_400_000 + 1;
  if (days < 1) return "The start date must be on or before the end date.";
  if (days > MAX_WINDOW_DAYS) return `The range can be at most ${MAX_WINDOW_DAYS} days.`;
  return undefined;
}

/** Analytics for a chosen date range: volume, spam rate, moderation outcome, language and label mix. */
export default function AnalyticsPage() {
  const [range, setRange] = useState(() => lastNDays(30));
  const error = rangeError(range);
  // Only valid ranges reach the API; an invalid edit keeps showing the last valid result.
  const [applied, setApplied] = useState(range);
  if (!error && (applied.from !== range.from || applied.to !== range.to)) setApplied(range);
  const iso = useMemo(() => dateRangeToIso(applied.from, applied.to), [applied]);

  const overview = useAnalyticsOverview(iso);
  const series = useAnalyticsTimeseries(iso);
  const o = overview.data;
  const outcomeRows = o
    ? [
        { key: "pending", label: "Pending", count: o.pendingModeration },
        { key: "approved", label: "Approved", count: o.approved },
        { key: "rejected", label: "Rejected", count: o.rejected },
      ]
    : [];

  return (
    <>
      <PageHeader title="Analytics" description="Explore comment volume, spam and moderation over time." />
      <DateRangePicker value={range} onChange={setRange} error={error} />

      {overview.isPending ? (
        <KpiSkeleton count={4} />
      ) : overview.isError ? (
        <ErrorState error={overview.error} onRetry={overview.refetch} title="Couldn't load analytics" />
      ) : o.totalComments === 0 ? (
        <NoCommentsYet />
      ) : (
        <section aria-label="Summary" className="grid grid-cols-2 gap-4 lg:grid-cols-4">
          <KpiCard label="Total comments" value={formatNumber(o.totalComments)} />
          <KpiCard label="Spam" value={formatNumber(o.spamComments)} hint={`${formatPercent(o.spamRate)} of total`} />
          <KpiCard label="Pending review" value={formatNumber(o.pendingModeration)} />
          <KpiCard label="Degraded enrichments" value={formatNumber(o.degradedCount)} />
        </section>
      )}

      {series.isPending ? (
        <Skeleton className="h-80" />
      ) : series.isError ? (
        <ErrorState error={series.error} onRetry={series.refetch} title="Couldn't load the time series" />
      ) : (
        <VolumeChart data={series.data} description={`${applied.from} to ${applied.to}, per day`} />
      )}

      {o && o.totalComments > 0 && (
        <div className="grid gap-4 lg:grid-cols-3">
          <BreakdownCard title="Moderation outcome" rows={outcomeRows} />
          <BreakdownCard title="Languages" rows={toLanguageRows(o)} />
          <BreakdownCard title="Content labels" rows={toLabelRows(o)} />
        </div>
      )}
    </>
  );
}
