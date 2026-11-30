import type { Channel, ChannelType, Usage } from "@/lib/types";

export const typeNames: Record<ChannelType, string> = {
  email: "Email",
  webhook: "Webhook",
  slack: "Slack",
  discord: "Discord",
};

/** Why a channel gets nothing at the moment, if it doesn't. */
export function problemWith(channel: Channel, usage: Usage) {
  if (!usage.alertChannels.includes(channel.type))
    return "Not in your plan, so it gets no alerts.";
  if (channel.type === "email" && !channel.isVerified)
    return "Not confirmed yet, so it gets no alerts.";
  return null;
}
