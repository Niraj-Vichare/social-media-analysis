import { Link } from "react-router";
import { AlertTriangle, CheckCircle2, Clock, MessageSquare, ShieldAlert, XCircle } from "lucide-react";
import { buttonVariants } from "@/components/ui/button";
import { PageHeader } from "@/components/common/page";
import { ErrorState, NoCommentsYet } from "@/components/common/states";
import { BreakdownCard, KpiCard, KpiSkeleton, VolumeChart } from "@/components/common/analytics-visuals";
import { Skeleton } from "@/components/ui/skeleton";
import { useAnalyticsOverview, useAnalyticsTimeseries } from "@/hooks/use-comment-data";
import { useAuth } from "@/auth/auth-context";
import { toLabelRows, toLanguageRows } from "@/lib/analytics";
import { formatNumber, formatPercent } from "@/lib/format";

/** Overview of the last 30 days (server default window). */
export default function DashboardPage() {
  const { user } = useAuth();
  const overview = useAnalyticsOverview();
  const series = useAnalyticsTimeseries();
  const o = overview.data;

  return (
    <>
      <PageHeader
        title={user?.displayName ? `Welcome back, ${user.displayName}` : "Dashboard"}
        description="Last 30 days of comment activity."
        actions={
          <Link to="/moderation" className={buttonVariants({ variant: "outline" })}>
            Review queue
          </Link>
        }
      />

      {overview.isPending ? (
        <KpiSkeleton />
      ) : overview.isError ? (
        <ErrorState error={overview.error} onRetry={overview.refetch} title="Couldn't load metrics" />
      ) : o.totalComments === 0 ? (
        <NoCommentsYet />
      ) : (
        <section aria-label="Key metrics" className="grid grid-cols-2 gap-4 md:grid-cols-3 xl:grid-cols-6">
          <KpiCard label="Total comments" value={formatNumber(o.totalComments)} icon={MessageSquare} />
          <KpiCard
            label="Spam rate"
            value={formatPercent(o.spamRate)}
            hint={`${formatNumber(o.spamComments)} flagged`}
            icon={ShieldAlert}
            tone="text-destructive"
          />
          <KpiCard label="Pending review" value={formatNumber(o.pendingModeration)} icon={Clock} tone="text-warning-foreground" />
          <KpiCard label="Approved" value={formatNumber(o.approved)} icon={CheckCircle2} tone="text-success-foreground" />
          <KpiCard label="Rejected" value={formatNumber(o.rejected)} icon={XCircle} tone="text-destructive" />
          <KpiCard
            label="Degraded"
            value={formatNumber(o.degradedCount)}
            hint="Enriched with a dependency down"
            icon={AlertTriangle}
            tone="text-warning-foreground"
          />
        </section>
      )}

      {series.isPending ? (
        <Skeleton className="h-80" />
      ) : series.isError ? (
        <ErrorState error={series.error} onRetry={series.refetch} title="Couldn't load the time series" />
      ) : (
        <VolumeChart data={series.data} />
      )}

      {o && o.totalComments > 0 && (
        <div className="grid gap-4 lg:grid-cols-2">
          <BreakdownCard title="Languages" description="Detected comment language" rows={toLanguageRows(o)} />
          <BreakdownCard title="Content labels" description="Classifier output" rows={toLabelRows(o)} />
        </div>
      )}
    </>
  );
}
