import { PlusIcon } from "lucide-react";
import { Link, useSearchParams } from "react-router";
import { ProblemAlert } from "@/components/problem-alert";
import { Button } from "@/components/ui/button";
import {
  NativeSelect,
  NativeSelectOption,
} from "@/components/ui/native-select";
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
  const last = monitor.recentResponseMs.at(-1);
  return last === null ? "Failed" : formatMs(last ?? null);
}

export function DashboardPage() {
  const monitors = useMonitors();
  // In the address bar, so going back from a monitor keeps the filter.
  const [params, setParams] = useSearchParams();
  const filter = filters.find((f) => f.value === params.get("status"))?.value;

  if (monitors.isPending)
    return <Skeleton className="h-64 w-full" aria-label="Loading monitors" />;
  if (!monitors.data)
    return (
      <ProblemAlert
        error={monitors.error}
        onRetry={() => void monitors.refetch()}
      />
    );

  const all = monitors.data;
  const shown = filter ? all.filter((m) => m.status === filter) : all;

  return (
    <>
      <div className="flex flex-wrap items-center gap-3">
        <h1 className="mr-auto text-2xl font-semibold">Monitors</h1>
        {all.length > 0 && (
          <>
            <NativeSelect
              aria-label="Filter by status"
              value={filter ?? ""}
              onChange={(event) =>
                setParams(
                  event.target.value ? { status: event.target.value } : {},
                  { replace: true },
                )
              }
            >
              <NativeSelectOption value="">
                All ({all.length})
              </NativeSelectOption>
              {filters.map((f) => (
                <NativeSelectOption key={f.value} value={f.value}>
                  {f.label} ({all.filter((m) => m.status === f.value).length})
                </NativeSelectOption>
              ))}
            </NativeSelect>
            <Button asChild>
              <Link to="/app/monitors/new">
                <PlusIcon />
                New monitor
              </Link>
            </Button>
          </>
        )}
      </div>

      {/* The old list stays on screen when a refresh fails, so say that it is old. */}
      <ProblemAlert
        error={monitors.error}
        onRetry={() => void monitors.refetch()}
      />

      {all.length === 0 ? (
        <Onboarding />
      ) : shown.length === 0 ? (
        <p className="text-muted-foreground">No monitors have this status.</p>
      ) : (
        <Table>
          <TableHeader>
            <TableRow>
              <TableHead>Status</TableHead>
              <TableHead>Name</TableHead>
              <TableHead className="text-right">Uptime 24 h</TableHead>
              <TableHead className="text-right">Last response</TableHead>
              <TableHead>Recent checks</TableHead>
            </TableRow>
          </TableHeader>
          <TableBody>
            {shown.map((monitor) => (
              <TableRow key={monitor.id}>
                <TableCell>
                  <StatusBadge status={monitor.status} />
                </TableCell>
                <TableCell className="max-w-64">
                  <Link
                    className="block truncate font-medium hover:underline"
                    to={`/app/monitors/${monitor.id}`}
                  >
                    {monitor.name}
                  </Link>
                  <span className="block truncate text-xs text-muted-foreground">
                    {monitor.url ?? `${monitor.host}:${monitor.port}`}
                  </span>
                </TableCell>
                <TableCell className="text-right tabular-nums">
                  {formatUptime(monitor.uptime24h)}
                </TableCell>
                <TableCell className="text-right tabular-nums">
                  {lastResponse(monitor)}
                </TableCell>
                <TableCell>
                  <Sparkline values={monitor.recentResponseMs} />
                </TableCell>
              </TableRow>
            ))}
          </TableBody>
        </Table>
      )}
    </>
  );
}
