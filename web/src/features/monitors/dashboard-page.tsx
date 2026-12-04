import {
  ActivityIcon,
  CircleCheckIcon,
  CircleXIcon,
  GaugeIcon,
  ListFilterIcon,
  PlusIcon,
} from "lucide-react";
import { Link, useSearchParams } from "react-router";
import { EmptyState } from "@/components/empty-state";
import { PageHeader } from "@/components/page-header";
import { ProblemAlert } from "@/components/problem-alert";
import { SegmentedControl } from "@/components/segmented-control";
import { StatCard } from "@/components/stat-card";
import { Button } from "@/components/ui/button";
import { Card } from "@/components/ui/card";
import { Skeleton } from "@/components/ui/skeleton";
import {
  Table,
  TableBody,
  TableCell,
  TableHead,
  TableHeader,
  TableRow,
} from "@/components/ui/table";
import { formatMs, formatUptime } from "@/lib/format";
import type { Monitor, MonitorStatus } from "@/lib/types";
import { Onboarding } from "./onboarding";
import { monitorTarget } from "./monitor-target";
import { useMonitors } from "./queries";
import { Sparkline } from "./sparkline";
import { StatusBadge } from "./status-badge";

const filters: { value: MonitorStatus; label: string }[] = [
  { value: "up", label: "Up" },
  { value: "down", label: "Down" },
  { value: "paused", label: "Paused" },
  { value: "pending", label: "Pending" },
];

function lastResponse(monitor: Monitor) {
  // A heartbeat has no response times, which must not read as failures.
  if (monitor.type === "heartbeat") return "—";
  const last = monitor.recentResponseMs.at(-1);
  return last === null ? "Failed" : formatMs(last ?? null);
}

/** The headline numbers, over every monitor whatever the filter shows. */
function Summary({ monitors }: { monitors: Monitor[] }) {
  const count = (status: MonitorStatus) =>
    monitors.filter((m) => m.status === status).length;
  const uptimes = monitors
    .map((m) => m.uptime24h)
    .filter((value) => value !== null);
  const average = uptimes.length
    ? uptimes.reduce((sum, value) => sum + value, 0) / uptimes.length
    : null;
  const down = count("down");

  return (
    <dl className="grid grid-cols-2 gap-3 lg:grid-cols-4">
      <StatCard label="Monitors" value={monitors.length} icon={ActivityIcon} />
      <StatCard
        label="Up"
        value={count("up")}
        icon={CircleCheckIcon}
        tone="good"
      />
      <StatCard
        label="Down"
        value={down}
        icon={CircleXIcon}
        tone={down > 0 ? "bad" : "quiet"}
      />
      <StatCard
        label="Average uptime, 24 h"
        value={formatUptime(average)}
        icon={GaugeIcon}
      />
    </dl>
  );
}

function Loading() {
  return (
    <div role="status" aria-label="Loading monitors" className="grid gap-6">
      <div className="grid grid-cols-2 gap-3 lg:grid-cols-4">
        {[0, 1, 2, 3].map((index) => (
          <Skeleton key={index} className="h-24 rounded-xl" />
        ))}
      </div>
      <Skeleton className="h-64 rounded-xl" />
    </div>
  );
}

export function DashboardPage() {
  const monitors = useMonitors();
  // In the address bar, so going back from a monitor keeps the filter.
  const [params, setParams] = useSearchParams();
  const filter = filters.find((f) => f.value === params.get("status"))?.value;

  if (monitors.isPending) return <Loading />;
  if (!monitors.data)
    return (
      <ProblemAlert
        error={monitors.error}
        onRetry={() => void monitors.refetch()}
      />
    );

  const all = monitors.data;
  const shown = filter ? all.filter((m) => m.status === filter) : all;
  const options = [
    { value: "", label: "All", count: all.length },
    ...filters.map((f) => ({
      ...f,
      count: all.filter((m) => m.status === f.value).length,
    })),
  ];

  return (
    <>
      <PageHeader
        title="Monitors"
        description="Everything PingWatch is checking for you."
      >
        {all.length > 0 && (
          <Button asChild>
            <Link to="/app/monitors/new">
              <PlusIcon />
              New monitor
            </Link>
          </Button>
        )}
      </PageHeader>

      {/* The old list stays on screen when a refresh fails, so say that it is old. */}
      <ProblemAlert
        error={monitors.error}
        onRetry={() => void monitors.refetch()}
      />

      {all.length === 0 ? (
        <Onboarding />
      ) : (
        <>
          <Summary monitors={all} />
          <SegmentedControl
            label="Filter by status"
            value={filter ?? ""}
            onChange={(value) =>
              setParams(value ? { status: value } : {}, { replace: true })
            }
            options={options.map(({ value, label, count }) => ({
              value,
              label: (
                <>
                  {label}
                  <span className="text-xs tabular-nums opacity-70">
                    {count}
                  </span>
                </>
              ),
            }))}
          />
          {shown.length === 0 ? (
            <EmptyState
              icon={ListFilterIcon}
              title="No monitors have this status."
            />
          ) : (
            <MonitorTable monitors={shown} />
          )}
        </>
      )}
    </>
  );
}

function MonitorTable({ monitors }: { monitors: Monitor[] }) {
  return (
    <Card className="py-0">
      <Table>
        <TableHeader>
          <TableRow>
            <TableHead>Status</TableHead>
            <TableHead>Name</TableHead>
            <TableHead className="text-right">Uptime 24 h</TableHead>
            <TableHead className="hidden text-right sm:table-cell">
              Last response
            </TableHead>
            <TableHead className="hidden md:table-cell">
              Recent checks
            </TableHead>
          </TableRow>
        </TableHeader>
        <TableBody>
          {monitors.map((monitor) => (
            <TableRow key={monitor.id}>
              <TableCell>
                <StatusBadge status={monitor.status} />
              </TableCell>
              {/* Takes the spare width, and is cut off rather than widening the table. */}
              <TableCell className="w-full max-w-0 min-w-28">
                <Link
                  className="block truncate font-medium underline-offset-4 hover:underline"
                  to={`/app/monitors/${monitor.id}`}
                >
                  {monitor.name}
                </Link>
                <span className="block truncate text-xs text-muted-foreground">
                  {monitorTarget(monitor)}
                </span>
              </TableCell>
              <TableCell className="text-right tabular-nums">
                {formatUptime(monitor.uptime24h)}
              </TableCell>
              <TableCell className="hidden text-right tabular-nums sm:table-cell">
                {lastResponse(monitor)}
              </TableCell>
              <TableCell className="hidden md:table-cell">
                {monitor.type === "heartbeat" ? (
                  <span className="text-muted-foreground">—</span>
                ) : (
                  <Sparkline values={monitor.recentResponseMs} />
                )}
              </TableCell>
            </TableRow>
          ))}
        </TableBody>
      </Table>
    </Card>
  );
}
