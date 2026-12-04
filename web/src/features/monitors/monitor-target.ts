import type { Monitor } from "@/lib/types";

/** What a monitor watches, in one line. */
export const monitorTarget = (monitor: Monitor) =>
  monitor.type === "heartbeat"
    ? "Heartbeat from your job"
    : (monitor.url ?? `${monitor.host}:${monitor.port}`);