import { keepPreviousData, useQuery } from "@tanstack/react-query";
import { CircleCheckIcon, CircleXIcon, ShieldCheckIcon } from "lucide-react";
import { Link, useSearchParams } from "react-router";
import { EmptyState } from "@/components/empty-state";
import { PageHeader } from "@/components/page-header";
import { Pill } from "@/components/pill";
import { ProblemAlert } from "@/components/problem-alert";
import { SegmentedControl } from "@/components/segmented-control";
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
import { POLL_MS } from "@/features/monitors/queries";
import { api } from "@/lib/api";
import { formatDateTime, formatDuration } from "@/lib/format";
import type { Incident, Paged } from "@/lib/types";
import { useTimeZone } from "@/lib/account";

const PAGE_SIZE = 25;

export function IncidentsPage() {
  // In the address bar, so going back from a monitor keeps the filter and page.
  const [params, setParams] = useSearchParams();
  const timeZone = useTimeZone();
  const requested = params.get("status");
  const status =
    requested === "open" || requested === "resolved" ? requested : "";
  const page = Math.max(1, Math.floor(Number(params.get("page")) || 1));

  const incidents = useQuery({
    queryKey: ["incidents", status, page],
    queryFn: () => {
      const query = new URLSearchParams({
        page: String(page),
        pageSize: String(PAGE_SIZE),
      });
      if (status) query.set("status", status);
      return api<Paged<Incident>>(`/incidents?${query}`);
    },
    refetchInterval: POLL_MS,
    // The old page stays while the next one loads.
    placeholderData: keepPreviousData,
  });

  const show = (nextStatus: string, nextPage: number) =>
    setParams(
      {
        ...(nextStatus ? { status: nextStatus } : {}),
        ...(nextPage > 1 ? { page: String(nextPage) } : {}),
      },
      { replace: true },
    );

  return (
    <>
      <PageHeader
        title="Incidents"
        description="When something was down, for how long, and why."
      />
      <SegmentedControl
        label="Filter incidents"
        value={status}
        onChange={(value) => show(value, 1)}
        options={[
          { value: "", label: "All" },
          { value: "open", label: "Open" },
          { value: "resolved", label: "Resolved" },
        ]}
      />

      <ProblemAlert
        error={incidents.error}
        onRetry={() => void incidents.refetch()}
      />
      {incidents.isPending && (
        <Skeleton className="h-64 w-full" aria-label="Loading incidents" />
      )}

      {incidents.data?.items.length === 0 && (
        <EmptyState
          icon={ShieldCheckIcon}
          title={
            page > 1
              ? "There are no more incidents."
              : status === "open"
                ? "Nothing is down right now."
                : "No incidents yet."
          }
        />
      )}

      {incidents.data && incidents.data.items.length > 0 && (
        <Card className="py-0">
          <Table>
            <TableHeader>
              <TableRow>
                <TableHead>State</TableHead>
                <TableHead>Monitor</TableHead>
                <TableHead>Started</TableHead>
                <TableHead className="text-right">Lasted</TableHead>
                <TableHead>Cause</TableHead>
              </TableRow>
            </TableHeader>
            <TableBody>
              {incidents.data.items.map((incident) => (
                <TableRow key={incident.id}>
                  <TableCell>
                    <Pill
                      tone={incident.resolvedAt ? "good" : "bad"}
                      icon={incident.resolvedAt ? CircleCheckIcon : CircleXIcon}
                    >
                      {incident.resolvedAt ? "Resolved" : "Open"}
                    </Pill>
                  </TableCell>
                  <TableCell className="max-w-64">
                    <Link
                      className="block truncate font-medium hover:underline"
                      to={`/app/monitors/${incident.monitorId}`}
                    >
                      {incident.monitorName}
                    </Link>
                  </TableCell>
                  <TableCell>
                    {formatDateTime(incident.startedAt, timeZone)}
                  </TableCell>
                  <TableCell className="text-right">
                    {incident.durationSec === null
                      ? "Ongoing"
                      : formatDuration(incident.durationSec)}
                  </TableCell>
                  <TableCell className="max-w-80 whitespace-normal">
                    {incident.cause}
                  </TableCell>
                </TableRow>
              ))}
            </TableBody>
          </Table>
        </Card>
      )}

      {(page > 1 || incidents.data?.hasMore) && (
        <nav aria-label="Pages" className="flex items-center justify-end gap-3">
          <Button
            variant="outline"
            size="sm"
            disabled={page <= 1}
            onClick={() => show(status, page - 1)}
          >
            Previous
          </Button>
          <span className="text-sm text-muted-foreground">Page {page}</span>
          <Button
            variant="outline"
            size="sm"
            disabled={!incidents.data?.hasMore || incidents.isPlaceholderData}
            onClick={() => show(status, page + 1)}
          >
            Next
          </Button>
        </nav>
      )}
    </>
  );
}
