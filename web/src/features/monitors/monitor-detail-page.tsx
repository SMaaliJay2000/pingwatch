import { useQueries, useQueryClient } from "@tanstack/react-query";
import {
  CalendarClockIcon,
  ClockAlertIcon,
  ClockIcon,
  HourglassIcon,
  RefreshCwIcon,
  SearchXIcon,
} from "lucide-react";
import { useEffect, useState } from "react";
import { Link, useParams } from "react-router";
import { EmptyState } from "@/components/empty-state";
import { PageHeader } from "@/components/page-header";
import { ProblemAlert } from "@/components/problem-alert";
import { SegmentedControl } from "@/components/segmented-control";
import { Alert, AlertDescription, AlertTitle } from "@/components/ui/alert";
import { Button } from "@/components/ui/button";
import { Card, CardContent, CardHeader, CardTitle } from "@/components/ui/card";
import { Skeleton } from "@/components/ui/skeleton";
import { api } from "@/lib/api";
import { useTimeZone } from "@/lib/account";
import { ApiError } from "@/lib/api-error";
import {
  formatDateTime,
  formatInterval,
  formatSchedule,
  formatSpan,
  formatUptime,
  timeAgo,
} from "@/lib/format";
import type { Monitor, Stats, StatsRange } from "@/lib/types";
import { HeartbeatAddress } from "./heartbeat-address";
import { MonitorActions } from "./monitor-actions";
import { IncidentList, RecentChecks } from "./monitor-history";
import { monitorTarget } from "./monitor-target";
import { useMonitor } from "./queries";
import { ResponseTimeChart } from "./response-time-chart";
import { StatusBadge } from "./status-badge";

// The uptime cards show these.
const ranges: { value: StatsRange; label: string }[] = [
  { value: "24h", label: "24 hours" },
  { value: "7d", label: "7 days" },
  { value: "30d", label: "30 days" },
  { value: "90d", label: "90 days" },
];

// The chart also has the last hour, in one-minute points, for a monitor that is checked often.
const chartRanges: { value: StatsRange; label: string }[] = [
  { value: "1h", label: "1 hour" },
  ...ranges,
];

/**
 * Checks can run less often than set: when many monitors share one host, or when the
 * worker is behind. `asOf` is when the monitor was fetched.
 */
function isOverdue(monitor: Monitor, asOf: number) {
  return (
    // A late heartbeat is the job's lateness, and shows as down.
    monitor.type !== "heartbeat" &&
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
      <EmptyState
        icon={SearchXIcon}
        title="Monitor not found"
        text="It may have been deleted."
      >
        <Button asChild variant="outline">
          <Link to="/app">Back to the dashboard</Link>
        </Button>
      </EmptyState>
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
    queries: chartRanges.map(({ value }) => ({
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
  const statsOf = (value: StatsRange) =>
    stats[chartRanges.findIndex((r) => r.value === value)];
  const selected = statsOf(range);
  const timeZone = useTimeZone();
  const isHeartbeat = monitor.type === "heartbeat";
  const lastSeen = isHeartbeat ? monitor.lastPingAt : monitor.lastCheckedAt;
  // While it is down, the deadline is long past, so it says nothing.
  const dueAt =
    isHeartbeat &&
    monitor.pingDueAt &&
    monitor.status !== "down" &&
    monitor.status !== "paused" &&
    Date.parse(monitor.pingDueAt) > asOf
      ? monitor.pingDueAt
      : null;

  return (
    <>
      <PageHeader
        back={{ to: "/app", label: "Monitors" }}
        title={
          <span className="flex flex-wrap items-center gap-3">
            <span className="min-w-0 break-words">{monitor.name}</span>
            <StatusBadge status={monitor.status} />
          </span>
        }
        description={
          <>
            <span className="block break-all">{monitorTarget(monitor)}</span>
            <span className="mt-2 flex flex-wrap gap-x-4 gap-y-1">
              <span className="flex items-center gap-1.5">
                <RefreshCwIcon aria-hidden="true" className="size-3.5" />
                {isHeartbeat
                  ? monitor.scheduleTimes && monitor.scheduleDays
                    ? `Expected at ${formatSchedule(monitor.scheduleTimes, monitor.scheduleDays)} (${monitor.scheduleTimeZone?.replaceAll("_", " ")})`
                    : `Expected ${formatInterval(monitor.intervalSec).toLowerCase()}`
                  : formatInterval(monitor.intervalSec)}
              </span>
              {monitor.graceSec !== null && (
                <span className="flex items-center gap-1.5">
                  <HourglassIcon aria-hidden="true" className="size-3.5" />
                  {formatSpan(monitor.graceSec)} grace
                </span>
              )}
              <span className="flex items-center gap-1.5">
                <ClockIcon aria-hidden="true" className="size-3.5" />
                {lastSeen
                  ? `${isHeartbeat ? "Last call" : "Last checked"} ${timeAgo(lastSeen, asOf)}`
                  : isHeartbeat
                    ? "No call yet"
                    : "Not checked yet"}
              </span>
              {dueAt && (
                <span className="flex items-center gap-1.5">
                  <CalendarClockIcon aria-hidden="true" className="size-3.5" />
                  Next call due by {formatDateTime(dueAt, timeZone)}
                </span>
              )}
            </span>
          </>
        }
      >
        <MonitorActions monitor={monitor} />
      </PageHeader>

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

      {isHeartbeat && <HeartbeatAddress monitor={monitor} />}

      <dl className="grid grid-cols-2 gap-3 md:grid-cols-4">
        {ranges.map(({ value, label }) => {
          const uptime = statsOf(value).data?.uptimePct;
          return (
            <Card key={value} size="sm">
              <CardContent>
                <dt className="text-sm text-muted-foreground">
                  Uptime, {label}
                </dt>
                <dd className="text-2xl font-semibold tracking-tight tabular-nums">
                  {uptime === undefined ? "…" : formatUptime(uptime)}
                </dd>
              </CardContent>
            </Card>
          );
        })}
      </dl>

      {/* A heartbeat has no response to time. */}
      {!isHeartbeat && (
        <Card>
          <CardHeader className="flex flex-wrap items-center justify-between gap-2">
            <CardTitle>
              <h2>Average response time</h2>
            </CardTitle>
            <SegmentedControl
              label="Chart period"
              options={chartRanges}
              value={range}
              onChange={setRange}
            />
          </CardHeader>
          <CardContent>
            <ProblemAlert error={selected.error} />
            {selected.data ? (
              <ResponseTimeChart
                stats={selected.data}
                intervalSec={monitor.intervalSec}
              />
            ) : (
              !selected.error && <Skeleton className="h-64 w-full" />
            )}
          </CardContent>
        </Card>
      )}

      <IncidentList monitorId={monitor.id} />
      <RecentChecks monitorId={monitor.id} isHeartbeat={isHeartbeat} />
    </>
  );
}
