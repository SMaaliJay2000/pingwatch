import { useQuery } from "@tanstack/react-query";
import { CircleCheckIcon, CircleXIcon } from "lucide-react";
import { ProblemAlert } from "@/components/problem-alert";
import { Pill } from "@/components/pill";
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

/** For a heartbeat, each row is a call that arrived or one that didn't. */
export function RecentChecks({
  monitorId,
  isHeartbeat,
}: Props & { isHeartbeat: boolean }) {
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
          <h2>{isHeartbeat ? "Recent calls" : "Recent checks"}</h2>
        </CardTitle>
      </CardHeader>
      <CardContent className="grid gap-3">
        <ProblemAlert error={checks.error} />
        {checks.data?.items.length === 0 && (
          <p className="text-muted-foreground">
            {isHeartbeat ? "No calls yet." : "No checks yet."}
          </p>
        )}
        {checks.data && checks.data.items.length > 0 && (
          <Table>
            <TableHeader>
              <TableRow>
                <TableHead>Time</TableHead>
                <TableHead>Result</TableHead>
                {!isHeartbeat && (
                  <>
                    <TableHead>Status code</TableHead>
                    <TableHead className="text-right">Response</TableHead>
                  </>
                )}
                {/* Takes the spare width when there are fewer columns. */}
                <TableHead className={isHeartbeat ? "w-full" : undefined}>
                  Error
                </TableHead>
              </TableRow>
            </TableHeader>
            <TableBody>
              {checks.data.items.map((check) => (
                <TableRow key={check.checkedAt}>
                  <TableCell>
                    {formatDateTime(check.checkedAt, timeZone)}
                  </TableCell>
                  <TableCell>
                    <Pill
                      tone={check.isUp ? "good" : "bad"}
                      icon={check.isUp ? CircleCheckIcon : CircleXIcon}
                    >
                      {isHeartbeat
                        ? check.isUp
                          ? "Received"
                          : "Missed"
                        : check.isUp
                          ? "Passed"
                          : "Failed"}
                    </Pill>
                  </TableCell>
                  {!isHeartbeat && (
                    <>
                      <TableCell>{check.statusCode ?? "—"}</TableCell>
                      <TableCell className="text-right tabular-nums">
                        {formatMs(check.responseMs)}
                      </TableCell>
                    </>
                  )}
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
