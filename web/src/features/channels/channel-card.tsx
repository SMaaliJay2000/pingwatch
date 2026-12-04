import { useMutation, useQueryClient } from "@tanstack/react-query";
import { SendIcon } from "lucide-react";
import { ConfirmDelete } from "@/components/confirm-delete";
import { ProblemAlert } from "@/components/problem-alert";
import { Badge } from "@/components/ui/badge";
import { Button } from "@/components/ui/button";
import { Card, CardContent } from "@/components/ui/card";
import { Checkbox } from "@/components/ui/checkbox";
import { Label } from "@/components/ui/label";
import { api } from "@/lib/api";
import type { Channel, Usage } from "@/lib/types";
import { problemWith, typeIcons, typeNames } from "./channel-info";
import { TelegramConnect } from "./telegram-connect";
import { TestOutcome, type TestResult } from "./test-outcome";

export function ChannelCard({
  channel,
  usage,
}: {
  channel: Channel;
  usage: Usage;
}) {
  const queryClient = useQueryClient();
  const refresh = () =>
    queryClient.invalidateQueries({ queryKey: ["channels"] });

  const test = useMutation({
    mutationFn: () =>
      api<TestResult>(`/channels/${channel.id}/test`, { method: "POST" }),
    // A test that gets through confirms the channel.
    onSuccess: refresh,
  });
  const reminders = useMutation({
    mutationFn: (sendReminders: boolean) =>
      api<Channel>(`/channels/${channel.id}`, {
        method: "PUT",
        body: { type: channel.type, sendReminders },
      }),
    onSuccess: refresh,
  });
  const remove = useMutation({
    mutationFn: () =>
      api<void>(`/channels/${channel.id}`, { method: "DELETE" }),
    // Monitors list their channels, so they change too.
    onSuccess: () => queryClient.invalidateQueries(),
  });

  const destination = channel.email ?? channel.url ?? channel.chatName ?? "";
  const unconfirmed = channel.type === "email" && !channel.isVerified;
  const connecting = channel.type === "telegram" && !channel.isVerified;
  const problem = problemWith(channel, usage);
  const remindersId = `reminders-${channel.id}`;
  const TypeIcon = typeIcons[channel.type];

  return (
    <Card size="sm">
      <CardContent className="grid gap-3">
        <div className="flex flex-wrap items-start justify-between gap-3">
          <span
            aria-hidden="true"
            className="flex size-10 shrink-0 items-center justify-center rounded-lg bg-primary/10 text-primary dark:bg-primary/25 dark:text-indigo-200"
          >
            <TypeIcon className="size-4.5" />
          </span>
          <div className="min-w-0 flex-1 basis-52">
            <p className="flex flex-wrap items-center gap-2 font-medium">
              {typeNames[channel.type]}
              {unconfirmed && (
                <Badge variant="outline">Waiting for confirmation</Badge>
              )}
              {connecting && (
                <Badge variant="outline">
                  {channel.telegramLink ? "Waiting for Start" : "Not connected"}
                </Badge>
              )}
              {channel.hasSecret && <Badge variant="outline">Signed</Badge>}
            </p>
            <p className="text-sm break-all text-muted-foreground">
              {destination}
            </p>
            {problem && <p className="text-sm text-destructive">{problem}</p>}
          </div>
          <div className="flex gap-2">
            <Button
              variant="outline"
              size="sm"
              disabled={test.isPending || connecting}
              onClick={() => test.mutate()}
            >
              <SendIcon />
              {test.isPending
                ? "Sending…"
                : unconfirmed
                  ? "Resend confirmation"
                  : "Send test"}
            </Button>
            <ConfirmDelete
              name={`${typeNames[channel.type]} channel ${destination}`}
              description="Monitors that use it stop sending alerts there. This can't be undone."
              disabled={remove.isPending}
              onConfirm={() => remove.mutate()}
            />
          </div>
        </div>

        {channel.type === "telegram" && <TelegramConnect channel={channel} />}

        <div className="flex items-center gap-2 border-t pt-3">
          <Checkbox
            id={remindersId}
            checked={channel.sendReminders}
            disabled={reminders.isPending}
            onCheckedChange={(checked) => reminders.mutate(checked === true)}
          />
          <Label htmlFor={remindersId} className="font-normal">
            Remind me every hour while a monitor is down
          </Label>
        </div>

        <TestOutcome result={test.data} type={channel.type} />

        <ProblemAlert error={test.error ?? reminders.error ?? remove.error} />
      </CardContent>
    </Card>
  );
}
