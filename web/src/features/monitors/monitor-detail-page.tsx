import { useQueries, useQueryClient } from "@tanstack/react-query";
import { ClockAlertIcon } from "lucide-react";
import { useEffect, useState } from "react";
import { Link, useParams } from "react-router";
import { ProblemAlert } from "@/components/problem-alert";
import { Alert, AlertDescription, AlertTitle } from "@/components/ui/alert";
import { Button } from "@/components/ui/button";
import { Card, CardContent, CardHeader, CardTitle } from "@/components/ui/card";
import { Skeleton } from "@/components/ui/skeleton";
import { api } from "@/lib/api";
import { ApiError } from "@/lib/api-error";
import { formatInterval, formatUptime, timeAgo } from "@/lib/format";
import type { Monitor, Stats, StatsRange } from "@/lib/types";
import { MonitorActions } from "./monitor-actions";
import { IncidentList, RecentChecks } from "./monitor-history";
import { useMonitor } from "./queries";
import { ResponseTimeChart } from "./response-time-chart";
import { StatusBadge } from "./status-badge";

const ranges: { value: StatsRange; label: string }[] = [
  { value: "24h", label: "24 hours" },
  { value: "7d", label: "7 days" },
  { value: "30d", label: "30 days" },
  { value: "90d", label: "90 days" },
];

/**
 * Checks can run less often than set: when many monitors share one host, or when the
 * worker is behind. `asOf` is when the monitor was fetched.
 */
function isOverdue(monitor: Monitor, asOf: number) {
  return (
    monitor.status !== "paused" &&
    monitor.lastCheckedAt !== null &&
    asOf - Date.parse(monitor.lastCheckedAt) >
      (monitor.intervalSec * 1.5 + 60) * 1000
  );
}

export function MonitorDetailPage() {
  const { id = "" } = useParams();
  const monitor = useMonitor(id);

  if (monitor.error instanceof ApiError && monitor.error.status === 404) {
    return (
      <>
        <h1 className="text-2xl font-semibold">Monitor not found</h1>
        <p>
          <Link className="underline" to="/app">
            Back to the dashboard
          </Link>
        </p>
      </>
    );
  }

  if (monitor.isPending)
    return (
      <Skeleton className="h-96 w-full" aria-label="Loading the monitor" />
    );
  if (!monitor.data)
    return (
      <ProblemAlert
        error={monitor.error}
        onRetry={() => void monitor.refetch()}
      />
    );

  return (
    <Detail
      key={id}
      monitor={monitor.data}
      asOf={monitor.dataUpdatedAt}
      error={monitor.error}
    />
  );
}

function Detail({
  monitor,
  asOf,
  error,
}: {
  monitor: Monitor;
  asOf: number;
  error: unknown;
}) {
  const [range, setRange] = useState<StatsRange>("24h");
  const stats = useQueries({
    queries: ranges.map(({ value }) => ({
      queryKey: ["monitors", monitor.id, "stats", value],
      queryFn: () => api<Stats>(`/monitors/${monitor.id}/stats?range=${value}`),
    })),
  });

  // Only the monitor is polled. When it reports a new check, everything under it is
  // fetched again, so the history never disagrees with the status above it.
  const queryClient = useQueryClient();
  useEffect(() => {
    void queryClient.invalidateQueries({
      queryKey: ["monitors", monitor.id],
      predicate: (query) => query.queryKey.length > 2,
    });
  }, [queryClient, monitor.id, monitor.status, monitor.lastCheckedAt]);
  const selected = stats[ranges.findIndex((r) => r.value === range)];

  return (
    <>
      <div className="flex flex-wrap items-start justify-between gap-4">
        <div className="min-w-0">
          <div className="flex items-center gap-3">
            <h1 className="truncate text-2xl font-semibold">{monitor.name}</h1>
            <StatusBadge status={monitor.status} />
          </div>
          <p className="break-all text-muted-foreground">
            {monitor.url ?? `${monitor.host}:${monitor.port}`}
          </p>
          <p className="text-sm text-muted-foreground">
            {formatInterval(monitor.intervalSec)}.{" "}
            {monitor.lastCheckedAt
              ? `Last checked ${timeAgo(monitor.lastCheckedAt, asOf)}.`
              : "Not checked yet."}
          </p>
        </div>
        <MonitorActions monitor={monitor} />
      </div>

      <ProblemAlert error={error} />

      {isOverdue(monitor, asOf) && (
        <Alert>
          <ClockAlertIcon />
          <AlertTitle>Checks are running later than set</AlertTitle>
          <AlertDescription>
            This can happen when many monitors use the same host, which we check
            only so often.
          </AlertDescription>
        </Alert>
      )}

      <dl className="grid grid-cols-2 gap-3 md:grid-cols-4">
        {ranges.map(({ value, label }, index) => (
          <Card key={value} size="sm">
            <CardContent>
              <dt className="text-sm text-muted-foreground">Uptime, {label}</dt>
              <dd className="text-2xl font-semibold tabular-nums">
                {stats[index].data
                  ? formatUptime(stats[index].data.uptimePct)
                  : "…"}
              </dd>
            </CardContent>
          </Card>
        ))}
      </dl>

      <Card>
        <CardHeader className="flex flex-wrap items-center justify-between gap-2">
          <CardTitle>
            <h2>Average response time</h2>
          </CardTitle>
          <div role="group" aria-label="Chart period" className="flex gap-1">
            {ranges.map(({ value, label }) => (
              <Button
                key={value}
                size="sm"
                variant={range === value ? "secondary" : "ghost"}
                aria-pressed={range === value}
                onClick={() => setRange(value)}
              >
                {label}
              </Button>
            ))}
          </div>
        </CardHeader>
        <CardContent>
          <ProblemAlert error={selected.error} />
          {selected.data ? (
            <ResponseTimeChart stats={selected.data} />
          ) : (
            !selected.error && <Skeleton className="h-64 w-full" />
          )}
        </CardContent>
      </Card>

      <IncidentList monitorId={monitor.id} />
      <RecentChecks monitorId={monitor.id} />
    </>
  );
}
