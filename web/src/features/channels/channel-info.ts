import {
  HashIcon,
  MailIcon,
  MessageCircleIcon,
  SendHorizontalIcon,
  UsersIcon,
  WebhookIcon,
  type LucideIcon,
} from "lucide-react";
import type { Channel, ChannelType, Usage } from "@/lib/types";

export const typeIcons: Record<ChannelType, LucideIcon> = {
  email: MailIcon,
  webhook: WebhookIcon,
  slack: HashIcon,
  discord: MessageCircleIcon,
  teams: UsersIcon,
  telegram: SendHorizontalIcon,
};

export const typeNames: Record<ChannelType, string> = {
  email: "Email",
  webhook: "Webhook",
  slack: "Slack",
  discord: "Discord",
  teams: "Microsoft Teams",
  telegram: "Telegram",
};

/** Which plans to name beside a type the current plan lacks. */
export const plansWith = (type: ChannelType) =>
  type === "teams" ? "Pro plan" : "paid plans";

/** Why a channel gets nothing at the moment, if it doesn't. */
export function problemWith(channel: Channel, usage: Usage) {
  if (!usage.alertChannels.includes(channel.type))
    return "Not in your plan, so it gets no alerts.";
  if (channel.type === "email" && !channel.isVerified)
    return "Not confirmed yet, so it gets no alerts.";
  if (channel.type === "telegram" && !channel.isVerified)
    return "Not connected to a chat yet, so it gets no alerts.";
  return null;
}
