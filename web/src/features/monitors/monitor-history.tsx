import { useQuery } from "@tanstack/react-query";
import { CircleCheckIcon, CircleXIcon } from "lucide-react";
import { ProblemAlert } from "@/components/problem-alert";
import { Badge } from "@/components/ui/badge";
import { Card, CardContent, CardHeader, CardTitle } from "@/components/ui/card";
import {
  Table,
  TableBody,
  TableCell,
  TableHead,
  TableHeader,
  TableRow,
} from "@/components/ui/table";
import { api } from "@/lib/api";
import { formatDateTime, formatDuration, formatMs } from "@/lib/format";
import type { CheckResult, Incident, Paged } from "@/lib/types";
import { useTimeZone } from "@/lib/account";

type Props = { monitorId: string };

export function IncidentList({ monitorId }: Props) {
  const timeZone = useTimeZone();

  const incidents = useQuery({
    queryKey: ["monitors", monitorId, "incidents"],
    queryFn: () =>
      api<Paged<Incident>>(`/incidents?monitorId=${monitorId}&pageSize=10`),
  });

  return (
    <Card>
      <CardHeader>
        <CardTitle>
          <h2>Incidents</h2>
        </CardTitle>
      </CardHeader>
      <CardContent className="grid gap-3">
        <ProblemAlert error={incidents.error} />
        {incidents.data?.items.length === 0 && (
          <p className="text-muted-foreground">No incidents. Good.</p>
        )}
        {incidents.data && incidents.data.items.length > 0 && (
          <Table>
            <TableHeader>
              <TableRow>
                <TableHead>Started</TableHead>
                <TableHead>Cause</TableHead>
                <TableHead className="text-right">Lasted</TableHead>
              </TableRow>
            </TableHeader>
            <TableBody>
              {incidents.data.items.map((incident) => (
                <TableRow key={incident.id}>
                  <TableCell>
                    {formatDateTime(incident.startedAt, timeZone)}
                  </TableCell>
                  <TableCell className="max-w-80 whitespace-normal">
                    {incident.cause}
                  </TableCell>
                  <TableCell className="text-right">
                    {incident.durationSec === null
                      ? "Still open"
                      : formatDuration(incident.durationSec)}
                  </TableCell>
                </TableRow>
              ))}
            </TableBody>
          </Table>
        )}
      </CardContent>
    </Card>
  );
}

export function RecentChecks({ monitorId }: Props) {
  const timeZone = useTimeZone();

  const checks = useQuery({
    queryKey: ["monitors", monitorId, "results"],
    queryFn: () =>
      api<Paged<CheckResult>>(`/monitors/${monitorId}/results?pageSize=20`),
  });

  return (
    <Card>
      <CardHeader>
        <CardTitle>
          <h2>Recent checks</h2>
        </CardTitle>
      </CardHeader>
      <CardContent className="grid gap-3">
        <ProblemAlert error={checks.error} />
        {checks.data?.items.length === 0 && (
          <p className="text-muted-foreground">No checks yet.</p>
        )}
        {checks.data && checks.data.items.length > 0 && (
          <Table>
            <TableHeader>
              <TableRow>
                <TableHead>Time</TableHead>
                <TableHead>Result</TableHead>
                <TableHead>Status code</TableHead>
                <TableHead className="text-right">Response</TableHead>
                <TableHead>Error</TableHead>
              </TableRow>
            </TableHeader>
            <TableBody>
              {checks.data.items.map((check) => (
                <TableRow key={check.checkedAt}>
                  <TableCell>
                    {formatDateTime(check.checkedAt, timeZone)}
                  </TableCell>
                  <TableCell>
                    <Badge variant="outline">
                      {check.isUp ? (
                        <CircleCheckIcon className="text-emerald-600 dark:text-emerald-400" />
                      ) : (
                        <CircleXIcon className="text-destructive" />
                      )}
                      {check.isUp ? "Passed" : "Failed"}
                    </Badge>
                  </TableCell>
                  <TableCell>{check.statusCode ?? "—"}</TableCell>
                  <TableCell className="text-right tabular-nums">
                    {formatMs(check.responseMs)}
                  </TableCell>
                  <TableCell className="max-w-80 whitespace-normal">
                    {check.error}
                  </TableCell>
                </TableRow>
              ))}
            </TableBody>
          </Table>
        )}
      </CardContent>
    </Card>
  );
}
