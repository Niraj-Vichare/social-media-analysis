import { CartesianGrid, Line, LineChart, XAxis, YAxis } from "recharts";
import {
  ChartContainer,
  ChartLegend,
  ChartLegendContent,
  ChartTooltip,
  ChartTooltipContent,
} from "@/components/ui/chart";
import { Card, CardContent, CardDescription, CardHeader, CardTitle } from "@/components/ui/card";
import { Skeleton } from "@/components/ui/skeleton";
import { formatDay, formatNumber, formatPercent } from "@/lib/format";
import { cn } from "@/lib/utils";

/** Stat tile: label, headline value, optional context line. */
export function KpiCard({ label, value, hint, icon: Icon, tone }) {
  return (
    <Card size="sm">
      <CardHeader>
        <CardDescription className="flex items-center gap-1.5">
          {Icon && <Icon className={cn("size-4", tone)} aria-hidden="true" />}
          {label}
        </CardDescription>
        <CardTitle className="text-2xl font-semibold tabular-nums">{value}</CardTitle>
        {hint && <p className="text-xs text-muted-foreground">{hint}</p>}
      </CardHeader>
    </Card>
  );
}

/** KPI grid placeholder. */
export function KpiSkeleton({ count = 6 }) {
  return (
    <div className="grid grid-cols-2 gap-4 md:grid-cols-3 xl:grid-cols-6" role="status" aria-label="Loading metrics">
      {Array.from({ length: count }, (_, i) => (
        <Skeleton key={i} className="h-24" />
      ))}
    </div>
  );
}

// Categorical slots: totals = chart-1 (blue), spam = chart-2 (orange). Fixed by entity, never by rank.
const volumeConfig = {
  total: { label: "Total", color: "var(--chart-1)" },
  spam: { label: "Spam", color: "var(--chart-2)" },
};

/**
 * Total vs spam per day (one y-axis, two lines, legend + hover tooltip) with a table view for screen readers.
 * @param {{ data: Array<{ bucket: string, total: number, spam: number }>, title?: string, description?: string }} props
 */
export function VolumeChart({ data, title = "Comments vs spam", description = "Daily totals" }) {
  return (
    <Card>
      <CardHeader>
        <CardTitle>
          <h2>{title}</h2>
        </CardTitle>
        <CardDescription>{description}</CardDescription>
      </CardHeader>
      <CardContent>
        {data.length === 0 ? (
          <p className="py-12 text-center text-sm text-muted-foreground">No data in this period.</p>
        ) : (
          <>
            <ChartContainer config={volumeConfig} className="aspect-auto h-64 w-full" aria-hidden="true">
              <LineChart data={data} margin={{ left: 4, right: 12, top: 8 }}>
                <CartesianGrid vertical={false} />
                <XAxis dataKey="bucket" tickFormatter={formatDay} tickLine={false} axisLine={false} minTickGap={24} />
                <YAxis allowDecimals={false} tickLine={false} axisLine={false} width={40} />
                <ChartTooltip content={<ChartTooltipContent labelFormatter={(_, p) => formatDay(p?.[0]?.payload?.bucket)} />} />
                <ChartLegend content={<ChartLegendContent />} />
                <Line dataKey="total" type="monotone" stroke="var(--color-total)" strokeWidth={2} dot={false} activeDot={{ r: 4 }} />
                <Line dataKey="spam" type="monotone" stroke="var(--color-spam)" strokeWidth={2} dot={false} activeDot={{ r: 4 }} />
              </LineChart>
            </ChartContainer>
            <details className="mt-3 text-sm">
              <summary className="cursor-pointer text-muted-foreground">View as table</summary>
              <div className="mt-2 max-h-64 overflow-auto">
                <table className="w-full text-left text-xs">
                  <caption className="sr-only">{title}</caption>
                  <thead>
                    <tr>
                      <th scope="col" className="py-1">Day</th>
                      <th scope="col" className="py-1 text-right">Total</th>
                      <th scope="col" className="py-1 text-right">Spam</th>
                    </tr>
                  </thead>
                  <tbody>
                    {data.map((d) => (
                      <tr key={d.bucket} className="border-t">
                        <td className="py-1">{formatDay(d.bucket)}</td>
                        <td className="py-1 text-right tabular-nums">{formatNumber(d.total)}</td>
                        <td className="py-1 text-right tabular-nums">{formatNumber(d.spam)}</td>
                      </tr>
                    ))}
                  </tbody>
                </table>
              </div>
            </details>
          </>
        )}
      </CardContent>
    </Card>
  );
}

/**
 * Ranked horizontal bars as an accessible list (each row states its label, count and share).
 * @param {{ title: string, rows: Array<{ key: string, label: string, count: number }>, emptyText?: string }} props
 */
export function BreakdownCard({ title, description, rows, emptyText = "No data in this period." }) {
  const total = rows.reduce((s, r) => s + r.count, 0);
  const max = Math.max(1, ...rows.map((r) => r.count));
  return (
    <Card>
      <CardHeader>
        <CardTitle>
          <h2>{title}</h2>
        </CardTitle>
        {description && <CardDescription>{description}</CardDescription>}
      </CardHeader>
      <CardContent>
        {rows.length === 0 ? (
          <p className="py-6 text-center text-sm text-muted-foreground">{emptyText}</p>
        ) : (
          <ul className="space-y-3">
            {rows.map((r) => (
              <li key={r.key} className="grid gap-1">
                <div className="flex items-baseline justify-between gap-2 text-sm">
                  <span className="truncate font-medium">{r.label}</span>
                  <span className="text-muted-foreground tabular-nums">
                    {formatNumber(r.count)} · {formatPercent(total ? r.count / total : 0)}
                  </span>
                </div>
                <div className="h-2 rounded-full bg-muted" aria-hidden="true">
                  <div className="h-2 rounded-full bg-chart-1" style={{ width: `${(r.count / max) * 100}%` }} />
                </div>
              </li>
            ))}
          </ul>
        )}
      </CardContent>
    </Card>
  );
}
