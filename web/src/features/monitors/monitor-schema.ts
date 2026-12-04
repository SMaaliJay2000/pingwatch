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
    // A heartbeat runs every so often, or at set times on set days, in a zone.
    schedule: z.enum(["every", "times"]),
    times: z.array(z.string()),
    days: z.array(z.string()),
    timeZone: z.string(),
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

    if (values.type === "heartbeat" && values.schedule === "times") {
      if (!values.times.every((time) => /^([01]\d|2[0-3]):[0-5]\d$/.test(time)))
        fail("times", "Enter a time in every box.");
      else if (new Set(values.times).size !== values.times.length)
        fail("times", "Use each time once.");
      if (values.days.length === 0) fail("days", "Choose at least one day.");
      if (!values.timeZone) fail("timeZone", "Choose a time zone.");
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
  defaultTimeZone: string,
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
    schedule: monitor?.scheduleTimes ? "times" : "every",
    // Empty, so a job isn't watched for a time nobody chose.
    times: monitor?.scheduleTimes ?? [""],
    days: (monitor?.scheduleDays ?? [0, 1, 2, 3, 4, 5, 6]).map(String),
    timeZone: monitor?.scheduleTimeZone ?? defaultTimeZone,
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
    channelIds: includeChannels ? values.channelIds : undefined,
  };
  const intervalSec = values.intervalSec
    ? Number(values.intervalSec)
    : undefined;

  // Nothing is checked from our side, so there is no target and no timeout.
  if (values.type === "heartbeat") {
    const graceSec = values.graceSec ? Number(values.graceSec) : undefined;

    return values.schedule === "times"
      ? {
          ...common,
          graceSec,
          scheduleTimes: values.times,
          scheduleDays: values.days.map(Number),
          scheduleTimeZone: values.timeZone,
        }
      : { ...common, graceSec, intervalSec };
  }

  return {
    ...common,
    intervalSec,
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
const renamedFields: Record<string, string> = {
  timeoutMs: "timeoutSec",
  scheduleTimes: "times",
  scheduleDays: "days",
  scheduleTimeZone: "timeZone",
};

export const formField = (apiField: string) =>
  (renamedFields[apiField] ?? apiField) as keyof MonitorFormValues;
