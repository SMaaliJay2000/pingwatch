import type { Usage } from "@/lib/types";
import { checkFrequency, historyLength } from "./plans";

function Meter({
  label,
  used,
  limit,
}: {
  label: string;
  used: number;
  limit: number;
}) {
  const over = used > limit;
  const full = used >= limit;

  return (
    <div className="grid gap-1.5">
      <div className="flex justify-between gap-2 text-sm">
        <span>{label}</span>
        {/* Words as well as colour say when a limit is reached. */}
        <span className="tabular-nums">
          {used} of {limit}
          {over ? " (over the limit)" : full ? " (limit reached)" : ""}
        </span>
      </div>
      <div
        role="meter"
        aria-label={label}
        aria-valuemin={0}
        aria-valuemax={limit}
        aria-valuenow={Math.min(used, limit)}
        aria-valuetext={`${used} of ${limit}`}
        className="h-2 overflow-hidden rounded-full bg-muted"
      >
        <div
          className={`h-full rounded-full ${full ? "bg-[#fab219]" : "bg-primary"}`}
          style={{ width: `${Math.min(100, (used / limit) * 100)}%` }}
        />
      </div>
    </div>
  );
}

export function UsageSummary({ usage }: { usage: Usage }) {
  return (
    <div className="grid gap-4">
      <div className="grid gap-4 sm:grid-cols-2">
        <Meter label="Monitors" {...usage.monitors} />
        <Meter label="Status pages" {...usage.statusPages} />
      </div>
      {usage.monitors.used > usage.monitors.limit && (
        <p className="text-sm">
          Paused monitors count too. To add new ones, delete some or upgrade.
        </p>
      )}
      <p className="text-sm text-muted-foreground">
        Checks as often as {checkFrequency(usage.minIntervalSec)}.{" "}
        {historyLength(usage.retentionDays)} of check history.
      </p>
    </div>
  );
}
