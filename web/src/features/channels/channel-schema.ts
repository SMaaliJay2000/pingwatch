import { z } from "zod";
import { parseWebAddress } from "@/features/monitors/web-address";

// What each kind of URL must start with. The API checks again, and more closely.
const urlRules = {
  webhook: {
    starts: /^https?:\/\//i,
    message: "Enter a full http or https URL.",
  },
  slack: {
    starts: /^https:\/\/hooks\.slack\.com\//i,
    message: "Paste a Slack webhook URL (https://hooks.slack.com/…).",
  },
  discord: {
    starts: /^https:\/\/discord(app)?\.com\/api\/webhooks\//i,
    message:
      "Paste a Discord webhook URL (https://discord.com/api/webhooks/…).",
  },
  teams: {
    starts:
      /^https:\/\/[a-z0-9.-]+\.(api\.powerplatform\.com|logic\.azure\.com)(:\d+)?\//i,
    message:
      "Paste the webhook URL of a Teams workflow. Old connector links no longer work.",
  },
};

export const channelSchema = z
  .object({
    type: z.enum(["email", "webhook", "slack", "discord", "teams", "telegram"]),
    email: z.string(),
    url: z.string(),
    secret: z.string(),
    sendReminders: z.boolean(),
  })
  .superRefine((values, context) => {
    const fail = (path: string, message: string) =>
      context.addIssue({ code: "custom", path: [path], message });

    if (values.type === "email") {
      if (!z.email().safeParse(values.email.trim()).success)
        fail("email", "Enter one email address.");
      return;
    }

    // Nothing to enter: the chat is linked afterwards, in Telegram.
    if (values.type === "telegram") return;

    const url = values.url.trim();
    const rule = urlRules[values.type];
    if (!rule.starts.test(url) || !parseWebAddress(url))
      fail("url", rule.message);

    if (values.type === "webhook" && values.secret.length > 256)
      fail("secret", "Use 256 characters at the most.");
  });

export type ChannelFormValues = z.infer<typeof channelSchema>;

export const emptyChannel: ChannelFormValues = {
  type: "email",
  email: "",
  url: "",
  secret: "",
  sendReminders: true,
};

/** Only what the chosen type uses is sent. */
export function toChannelRequest(values: ChannelFormValues) {
  const { type, sendReminders } = values;

  if (type === "email")
    return { type, sendReminders, email: values.email.trim() };

  if (type === "telegram") return { type, sendReminders };

  return {
    type,
    sendReminders,
    url: values.url.trim(),
    secret: type === "webhook" ? values.secret || undefined : undefined,
  };
}
