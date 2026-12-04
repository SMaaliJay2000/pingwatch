import { useId } from "react";
import {
  Area,
  AreaChart,
  CartesianGrid,
  ReferenceArea,
  XAxis,
  YAxis,
  type TooltipContentProps,
} from "recharts";
import {
  ChartContainer,
  ChartTooltip,
  type ChartConfig,
} from "@/components/ui/chart";
import { formatDateTime, formatMs } from "@/lib/format";
import type { Stats } from "@/lib/types";
import { useTimeZone } from "@/lib/account";

const config = {
  avgMs: {
    label: "Average response",
    theme: { light: "#2a78d6", dark: "#3987e5" },
  },
} satisfies ChartConfig;

type Point = Stats["series"][number] & { time: number };

// How much time one point covers. The API's stats decide this.
const slotMs: Record<Stats["range"], number> = {
  "1h": 60_000,
  "24h": 5 * 60_000,
  "7d": 60 * 60_000,
  "30d": 24 * 60 * 60_000,
  "90d": 24 * 60 * 60_000,
};

// The red of a bad day on the status pages. The key under the chart says it in words.
const FAILED = "#d03b3b";
const bandOpacity = { all: 0.42, some: 0.16 };

type Band = { from: number; to: number; kind: keyof typeof bandOpacity };

/**
 * The stretches of the chart where checks failed. Failing points join into one stretch
 * when they are no further apart than `reach`, so a monitor checked less often than the
 * slots are wide doesn't turn one outage into stripes. A longer gap means nothing is known.
 */
function failureBands(points: Point[], slot: number, reach: number) {
  const bands: (Band & { lastPoint: number })[] = [];
  // Whether the point before failed, so that this one may extend its stretch.
  let failing = false;

  for (const point of points) {
    if (point.failures === 0) {
      failing = false;
      continue;
    }

    const kind = point.failures >= point.checks ? "all" : "some";
    const to = point.time + slot / 2;
    const previous = failing ? bands.at(-1) : undefined;
    if (previous?.kind === kind && point.time - previous.lastPoint <= reach) {
      previous.to = to;
      previous.lastPoint = point.time;
    } else {
      bands.push({
        from: point.time - slot / 2,
        to,
        kind,
        lastPoint: point.time,
      });
    }
    failing = true;
  }

  return bands;
}

function Key({ opacity, label }: { opacity: number; label: string }) {
  return (
    <li className="flex items-center gap-1.5">
      <span
        aria-hidden="true"
        className="size-3 rounded-xs border"
        style={{
          borderColor: FAILED,
          backgroundColor: `color-mix(in srgb, ${FAILED} ${opacity * 200}%, transparent)`,
        }}
      />
      {label}
    </li>
  );
}

// The 30 and 90 day points are whole UTC days, so their dates are read in UTC.
function label(time: number, range: Stats["range"], timeZone?: string) {
  const date = new Date(time);
  if (range === "1h" || range === "24h")
    return date.toLocaleTimeString(undefined, {
      hour: "2-digit",
      minute: "2-digit",
      timeZone,
    });
  return date.toLocaleDateString(undefined, {
    month: "short",
    day: "numeric",
    timeZone: range === "7d" ? timeZone : "UTC",
  });
}

function PointDetails({
  active,
  payload,
  range,
  timeZone,
}: Partial<TooltipContentProps> & {
  range: Stats["range"];
  timeZone: string | undefined;
}) {
  const point = active
    ? (payload?.[0]?.payload as Point | undefined)
    : undefined;
  if (!point) return null;

  return (
    <div className="rounded-lg border bg-background px-2.5 py-1.5 text-xs shadow-md">
      <p className="font-medium">
        {range === "1h" || range === "24h" || range === "7d"
          ? formatDateTime(point.at, timeZone)
          : label(point.time, range)}
      </p>
      <p>
        {point.avgMs === null
          ? "No successful checks"
          : `${formatMs(point.avgMs)} average`}
      </p>
      <p
        className={
          point.failures > 0
            ? "font-medium text-destructive"
            : "text-muted-foreground"
        }
      >
        {point.failures} of {point.checks} checks failed
      </p>
    </div>
  );
}

type Props = {
  stats: Stats;
  /** How often the monitor is checked. */
  intervalSec: number;
};

export function ResponseTimeChart({ stats, intervalSec }: Props) {
  const timeZone = useTimeZone();
  // An id of its own, without the characters a url() reference can't hold.
  const washId = `wash-${useId().replace(/[^\w-]/g, "")}`;
  const points: Point[] = stats.series.map((p) => ({
    ...p,
    time: Date.parse(p.at),
  }));

  // A period in which every check failed has no response times, but plenty to show.
  if (!points.some((p) => p.avgMs !== null || p.failures > 0)) {
    return (
      <p className="py-12 text-center text-muted-foreground">
        No response times for this period yet.
      </p>
    );
  }

  // Without a single response time the axis has no scale of its own, and then the red
  // wouldn't be drawn at all.
  const untimed = points.every((p) => p.avgMs === null);
  const slot = slotMs[stats.range];
  const bands = failureBands(
    points,
    slot,
    Math.max(slot, intervalSec * 1000) * 1.5,
  );

  return (
    <div className="grid gap-3">
      <ChartContainer config={config} className="aspect-auto h-64 w-full">
        <AreaChart
          data={points}
          accessibilityLayer
          margin={{ left: 8, right: 8, top: 12 }}
        >
          <defs>
            <linearGradient id={washId} x1="0" y1="0" x2="0" y2="1">
              <stop
                offset="0%"
                stopColor="var(--color-avgMs)"
                stopOpacity={0.22}
              />
              <stop
                offset="100%"
                stopColor="var(--color-avgMs)"
                stopOpacity={0}
              />
            </linearGradient>
          </defs>
          <CartesianGrid vertical={false} />
          <XAxis
            dataKey="time"
            type="number"
            scale="time"
            // Half a slot of room at each end, so the first and last bands show whole.
            domain={[
              points[0].time - slot / 2,
              points[points.length - 1].time + slot / 2,
            ]}
            tickFormatter={(time: number) => label(time, stats.range, timeZone)}
            tickLine={false}
            axisLine={false}
            minTickGap={40}
          />
          <YAxis
            width={72}
            domain={untimed ? [0, 1] : undefined}
            // Without this the fixed range is ignored when there is no data.
            allowDataOverflow={untimed}
            // The made-up scale means nothing, so it isn't shown.
            tick={!untimed}
            tickLine={false}
            axisLine={false}
            // A space that can't break, or long labels wrap onto two lines.
            tickFormatter={(ms: number) => `${ms.toLocaleString()}\u00a0ms`}
          />
          {bands.map((band) => (
            <ReferenceArea
              key={band.from}
              x1={band.from}
              x2={band.to}
              fill={FAILED}
              fillOpacity={bandOpacity[band.kind]}
              strokeOpacity={0}
            />
          ))}
          <ChartTooltip
            // Otherwise nothing shows over a point with no response time: where it was down.
            filterNull={false}
            content={(props) => (
              <PointDetails
                {...props}
                range={stats.range}
                timeZone={timeZone}
              />
            )}
          />
          <Area
            dataKey="avgMs"
            stroke="var(--color-avgMs)"
            strokeWidth={2}
            fill={`url(#${washId})`}
            // A single point has no line to show it.
            dot={points.length === 1}
            isAnimationActive={false}
          />
        </AreaChart>
      </ChartContainer>
      {bands.length > 0 && (
        <ul className="flex flex-wrap justify-end gap-x-5 gap-y-1 text-xs text-muted-foreground">
          {bands.some((band) => band.kind === "all") && (
            <Key opacity={bandOpacity.all} label="Down: every check failed" />
          )}
          {bands.some((band) => band.kind === "some") && (
            <Key opacity={bandOpacity.some} label="Some checks failed" />
          )}
        </ul>
      )}
    </div>
  );
}
