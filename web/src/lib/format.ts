/** Rounded down, so 99.999 never shows as 100%. */
export function formatUptime(percent: number | null) {
  return percent === null ? "—" : `${Math.floor(percent * 100) / 100}%`;
}

export function formatMs(ms: number | null) {
  return ms === null ? "—" : `${ms.toLocaleString()} ms`;
}

export function formatDuration(seconds: number) {
  const hours = Math.floor(seconds / 3600);
  const minutes = Math.floor((seconds % 3600) / 60);
  if (hours > 0) return `${hours} h ${minutes} min`;
  if (minutes > 0) return `${minutes} min ${seconds % 60} s`;
  return `${seconds} s`;
}

/** The zone if this browser knows it. Otherwise undefined, which means this device's. */
export function knownTimeZone(timeZone: string | null | undefined) {
  if (!timeZone) return undefined;
  try {
    new Intl.DateTimeFormat(undefined, { timeZone });
    return timeZone;
  } catch {
    // The server may know a newer zone. Showing local time beats an error page.
    return undefined;
  }
}

export function formatDateTime(iso: string, timeZone?: string) {
  return new Date(iso).toLocaleString(undefined, {
    dateStyle: "medium",
    timeStyle: "short",
    timeZone,
  });
}

/** "5 minutes", "1 hour", "2 days": in the largest unit that divides it exactly. */
export function formatSpan(seconds: number) {
  const [size, unit] =
    seconds % 86_400 === 0
      ? [86_400, "day"]
      : seconds % 3600 === 0
        ? [3600, "hour"]
        : seconds % 60 === 0
          ? [60, "minute"]
          : [1, "second"];
  const count = seconds / size;
  return `${count} ${unit}${count === 1 ? "" : "s"}`;
}

export function formatInterval(seconds: number) {
  if (seconds % 86_400 === 0)
    return seconds === 86_400 ? "Daily" : `Every ${seconds / 86_400} days`;
  if (seconds % 3600 === 0)
    return seconds === 3600 ? "Hourly" : `Every ${seconds / 3600} hours`;
  if (seconds % 60 === 0)
    return seconds === 60 ? "Every minute" : `Every ${seconds / 60} minutes`;
  return `Every ${seconds} seconds`;
}

const relative = new Intl.RelativeTimeFormat(undefined, { numeric: "auto" });

export function timeAgo(iso: string, now = Date.now()) {
  const seconds = Math.round((Date.parse(iso) - now) / 1000);
  const size = Math.abs(seconds);
  if (size < 60) return relative.format(seconds, "second");
  if (size < 3600) return relative.format(Math.round(seconds / 60), "minute");
  if (size < 86_400) return relative.format(Math.round(seconds / 3600), "hour");
  return relative.format(Math.round(seconds / 86_400), "day");
}
