import { useMutation, useQueryClient } from "@tanstack/react-query";
import { CheckIcon, CopyIcon, RefreshCwIcon } from "lucide-react";
import { useState } from "react";
import { Link } from "react-router";
import { ProblemAlert } from "@/components/problem-alert";
import {
  AlertDialog,
  AlertDialogAction,
  AlertDialogCancel,
  AlertDialogContent,
  AlertDialogDescription,
  AlertDialogFooter,
  AlertDialogHeader,
  AlertDialogTitle,
  AlertDialogTrigger,
} from "@/components/ui/alert-dialog";
import { Button } from "@/components/ui/button";
import { Card, CardContent, CardHeader, CardTitle } from "@/components/ui/card";
import { api } from "@/lib/api";
import { useTimeZone } from "@/lib/account";
import { formatDateTime } from "@/lib/format";
import { API_URL } from "@/lib/http";
import type { Monitor } from "@/lib/types";

/** The address a monitored job calls. It is served beside the API, not under its path. */
const pingAddress = (token: string) =>
  new URL(`/hb/${token}`, new URL(API_URL, window.location.origin)).href;

function waiting(monitor: Monitor, due: string | null) {
  if (monitor.status === "paused")
    return "This monitor is paused, so calls to this address are ignored.";
  if (!monitor.lastPingAt)
    // A job at set times is waited for from its first time; any other from its first call.
    return monitor.scheduleTimes
      ? `Waiting for the first call.${due ? ` If none arrives by ${due}, we alert you.` : ""}`
      : "Waiting for the first call. Until it arrives, nothing counts as late and no alerts are sent.";
  return null;
}

/** Text to copy into a job. It is never a link: opening it would count as a call. */
function Copyable({ text, label }: { text: string; label: string }) {
  const [result, setResult] = useState<"copied" | "failed">();

  return (
    <div className="grid gap-1.5">
      <div className="flex flex-wrap items-start gap-2">
        <code className="min-w-0 flex-1 basis-64 rounded-lg border bg-muted/50 px-3 py-2 text-sm break-all">
          {text}
        </code>
        <Button
          variant="outline"
          aria-label={`Copy the ${label}`}
          onClick={() =>
            void navigator.clipboard.writeText(text).then(
              () => setResult("copied"),
              () => setResult("failed"),
            )
          }
        >
          {result === "copied" ? <CheckIcon /> : <CopyIcon />}
          {result === "copied" ? "Copied" : "Copy"}
        </Button>
      </div>
      {result === "failed" && (
        <p role="alert" className="text-sm text-destructive">
          Couldn't copy it. Select the text and copy it yourself.
        </p>
      )}
    </div>
  );
}

export function HeartbeatAddress({ monitor }: { monitor: Monitor }) {
  const queryClient = useQueryClient();
  const timeZone = useTimeZone();
  const replace = useMutation({
    mutationFn: () =>
      api<Monitor>(`/monitors/${monitor.id}/heartbeat-token`, {
        method: "POST",
      }),
    onSuccess: () => queryClient.invalidateQueries(),
  });

  if (!monitor.heartbeatToken) return null;

  const address = pingAddress(monitor.heartbeatToken);
  const note = waiting(
    monitor,
    monitor.pingDueAt ? formatDateTime(monitor.pingDueAt, timeZone) : null,
  );

  return (
    <Card>
      <CardHeader>
        <CardTitle>
          <h2>Ping address</h2>
        </CardTitle>
      </CardHeader>
      <CardContent className="grid gap-5">
        {note && (
          <p role="status" className="font-medium">
            {note}
          </p>
        )}

        <div className="grid gap-5 xl:grid-cols-2">
          <div className="grid content-start gap-2">
            <p className="text-sm text-muted-foreground">
              Have your job call this address each time it finishes
              successfully. A GET or POST request works.{" "}
              <Link to="/app/help#heartbeat" className="underline">
                Step-by-step guide
              </Link>
            </p>
            {/* The key resets "Copied" when the address changes. */}
            <Copyable key={address} text={address} label="address" />
          </div>
          <div className="grid content-start gap-2">
            <p className="text-sm text-muted-foreground">
              For example, a cron job that runs at 2 a.m. The call is made only
              if the backup succeeds.
            </p>
            <Copyable
              key={`example ${address}`}
              text={`0 2 * * * /usr/local/bin/backup.sh && curl -fsS -m 10 --retry 3 -o /dev/null ${address}`}
              label="cron example"
            />
          </div>
        </div>

        <div className="flex flex-wrap items-center justify-between gap-3 border-t pt-4">
          <p className="max-w-3xl text-sm text-muted-foreground">
            Keep it private: anyone who has it can say your job ran. Opening it
            in a browser counts as a call too.
          </p>
          <AlertDialog>
            <AlertDialogTrigger asChild>
              <Button variant="ghost" disabled={replace.isPending}>
                <RefreshCwIcon />
                New address
              </Button>
            </AlertDialogTrigger>
            <AlertDialogContent>
              <AlertDialogHeader>
                <AlertDialogTitle>Replace the address?</AlertDialogTitle>
                <AlertDialogDescription>
                  The old address stops working at once. Until your job uses the
                  new one, its calls don't count, so you may be alerted.
                </AlertDialogDescription>
              </AlertDialogHeader>
              <AlertDialogFooter>
                <AlertDialogCancel>Cancel</AlertDialogCancel>
                <AlertDialogAction onClick={() => replace.mutate()}>
                  Replace address
                </AlertDialogAction>
              </AlertDialogFooter>
            </AlertDialogContent>
          </AlertDialog>
        </div>
        <ProblemAlert error={replace.error} />
      </CardContent>
    </Card>
  );
}
