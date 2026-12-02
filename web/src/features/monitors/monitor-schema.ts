import { z } from "zod";
import type { Monitor } from "@/lib/types";
import { parseWebAddress } from "./web-address";

export const usesUrl = (type: string) => type === "http" || type === "keyword";

const isPort = (text: string) =>
  /^\d+$/.test(text) && Number(text) >= 1 && Number(text) <= 65535;

// Every field is text, as typed. "" for the interval, timeout or port means the API's default.
// The API checks everything again, including the plan's limits.
export const monitorSchema = z
  .object({
    type: z.enum(["http", "keyword", "tcp", "ssl", "heartbeat"]),
    name: z.string(),
    url: z.string(),
    method: z.enum(["get", "head", "post"]),
    expectedStatus: z.string(),
    keyword: z.string(),
    keywordMode: z.enum(["contains", "not_contains"]),
    host: z.string(),
    port: z.string(),
    intervalSec: z.string(),
    graceSec: z.string(),
    timeoutSec: z.string(),
    channelIds: z.array(z.string()),
  })
  // All the rules are here, so every mistake shows at once.
  .superRefine((values, context) => {
    const fail = (path: string, message: string) =>
      context.addIssue({ code: "custom", path: [path], message });
    const name = values.name.trim();

    if (!name) fail("name", "Enter a name.");
    else if (name.length > 200) fail("name", "Use 200 characters at the most.");

    if (usesUrl(values.type)) {
      // Unlike the first-monitor box, this asks for the whole URL, so http or https is a choice.
      if (
        !/^https?:\/\//i.test(values.url.trim()) ||
        !parseWebAddress(values.url)
      ) {
        fail(
          "url",
          "Enter a full http or https URL, without a username or password.",
        );
      }
    } else if (values.type !== "heartbeat") {
      const host = values.host.trim();
      if (!host || /[\s/]/.test(host))
        fail(
          "host",
          "Enter a host name or IP address, without a scheme or path.",
        );

      const port = values.port.trim();
      if (
        values.type === "tcp" ? !isPort(port) : port !== "" && !isPort(port)
      ) {
        fail("port", "Enter a port from 1 to 65535.");
      }
    }

    if (values.type === "keyword") {
      if (!values.keyword) fail("keyword", "Enter the text to look for.");
      else if (values.keyword.length > 500)
        fail("keyword", "Use 500 characters at the most.");
      if (values.method === "head")
        fail(
          "method",
          "A keyword check needs a response body, so use GET or POST.",
        );
    }

    const timeout = values.timeoutSec.trim();

    if (
      values.type !== "heartbeat" &&
      timeout !== "" &&
      !(Number(timeout) >= 1 && Number(timeout) <= 30)
    ) {
      fail("timeoutSec", "Enter 1 to 30 seconds.");
    }
  });

export type MonitorFormValues = z.infer<typeof monitorSchema>;

export function toFormValues(
  monitor: Monitor | undefined,
  defaultChannelIds: string[],
): MonitorFormValues {
  return {
    type: monitor?.type ?? "http",
    name: monitor?.name ?? "",
    url: monitor?.url ?? "",
    method: monitor?.method ?? "get",
    expectedStatus: monitor?.expectedStatus ?? "200-399",
    keyword: monitor?.keyword ?? "",
    keywordMode: monitor?.keywordMode ?? "contains",
    host: monitor?.host ?? "",
    port: monitor?.port?.toString() ?? "",
    intervalSec: monitor?.intervalSec.toString() ?? "",
    graceSec: monitor?.graceSec?.toString() ?? "",
    timeoutSec: monitor ? String(monitor.timeoutMs / 1000) : "",
    channelIds: monitor?.channelIds ?? defaultChannelIds,
  };
}

/**
 * The create and update body. Leaving channelIds out means "the default" on create
 * and "no change" on update, which is right when there are no channels to choose from.
 */
export function toRequest(values: MonitorFormValues, includeChannels: boolean) {
  const optional = (text: string) => text.trim() || undefined;

  const common = {
    name: values.name.trim(),
    type: values.type,
    intervalSec: values.intervalSec ? Number(values.intervalSec) : undefined,
    channelIds: includeChannels ? values.channelIds : undefined,
  };

  // Nothing is checked from our side, so there is no target and no timeout.
  if (values.type === "heartbeat") {
    return {
      ...common,
      graceSec: values.graceSec ? Number(values.graceSec) : undefined,
    };
  }

  return {
    ...common,
    ...(usesUrl(values.type)
      ? {
          url: values.url.trim(),
          method: values.method,
          expectedStatus: optional(values.expectedStatus),
        }
      : {
          host: values.host.trim(),
          port: values.port.trim() ? Number(values.port) : undefined,
        }),
    ...(values.type === "keyword"
      ? { keyword: values.keyword, keywordMode: values.keywordMode }
      : {}),
    timeoutMs: values.timeoutSec.trim()
      ? Math.round(Number(values.timeoutSec) * 1000)
      : undefined,
  };
}

/** The API's field names that differ from the form's. */
export const formField = (apiField: string) =>
  (apiField === "timeoutMs"
    ? "timeoutSec"
    : apiField) as keyof MonitorFormValues;
