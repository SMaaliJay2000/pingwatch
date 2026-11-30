import { TriangleAlertIcon } from "lucide-react";
import { Alert, AlertTitle } from "@/components/ui/alert";
import { Checkbox } from "@/components/ui/checkbox";
import { Label } from "@/components/ui/label";
import type { Channel, Usage } from "@/lib/types";

const typeNames = {
  email: "Email",
  webhook: "Webhook",
  slack: "Slack",
  discord: "Discord",
};

/** Why a channel gets nothing at the moment, if it doesn't. */
function problemWith(channel: Channel, usage: Usage) {
  if (!usage.alertChannels.includes(channel.type))
    return "Not in your plan, so it gets no alerts.";
  if (channel.type === "email" && !channel.isVerified)
    return "Not confirmed yet, so it gets no alerts.";
  return null;
}

type Props = {
  channels: Channel[];
  usage: Usage;
  selected: string[];
  onChange: (ids: string[]) => void;
  error?: string;
};

export function ChannelPicker({
  channels,
  usage,
  selected,
  onChange,
  error,
}: Props) {
  const willAlert = channels.some(
    (c) => selected.includes(c.id) && !problemWith(c, usage),
  );

  return (
    <fieldset className="grid gap-3">
      <legend className="mb-2 text-sm font-medium">Alert channels</legend>
      {channels.map((channel) => {
        const id = `channel-${channel.id}`;
        const problem = problemWith(channel, usage);

        return (
          <div key={channel.id} className="flex items-start gap-2">
            <Checkbox
              id={id}
              checked={selected.includes(channel.id)}
              onCheckedChange={(checked) =>
                onChange(
                  checked === true
                    ? [...selected, channel.id]
                    : selected.filter((other) => other !== channel.id),
                )
              }
            />
            <div className="grid gap-1">
              <Label htmlFor={id} className="break-all">
                {typeNames[channel.type]}: {channel.email ?? channel.url}
              </Label>
              {problem && (
                <p className="text-xs text-muted-foreground">{problem}</p>
              )}
            </div>
          </div>
        );
      })}
      {error && <p className="text-sm text-destructive">{error}</p>}
      {/* A monitor that silently tells nobody is the worst kind. */}
      {!willAlert && (
        <Alert>
          <TriangleAlertIcon />
          <AlertTitle>This monitor won't alert anyone.</AlertTitle>
        </Alert>
      )}
    </fieldset>
  );
}
