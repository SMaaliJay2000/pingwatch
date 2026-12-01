import { formatUptime } from "@/lib/format";
import { styleFor } from "./day-styles";

const DAY_MS = 86_400_000;

type Props = { name: string; days: (number | null)[]; firstDay: string };

/** One bar for each UTC day, oldest first. */
export function UptimeBars({ name, days, firstDay }: Props) {
  const start = Date.parse(firstDay);
  const failed = days.filter((day) => day !== null && day < 100).length;
  const measured = days.filter((day) => day !== null).length;
  const summary =
    `${name}: daily uptime for the last ${days.length} days. ` +
    `${measured} days have data, and ${failed} of them had failures.`;

  return (
    <div role="img" aria-label={summary} className="flex h-9 gap-px sm:gap-0.5">
      {days.map((uptime, index) => {
        const date = new Date(start + index * DAY_MS).toLocaleDateString(
          undefined,
          { dateStyle: "medium", timeZone: "UTC" },
        );

        return (
          <span
            key={index}
            title={`${date}: ${uptime === null ? "No data" : `${formatUptime(uptime)} uptime`}`}
            className={`min-w-0 flex-1 rounded-xs ${styleFor(uptime).color}`}
          />
        );
      })}
    </div>
  );
}
