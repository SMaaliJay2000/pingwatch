import {
  CartesianGrid,
  Line,
  LineChart,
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

const config = {
  avgMs: {
    label: "Average response",
    theme: { light: "#2a78d6", dark: "#3987e5" },
  },
} satisfies ChartConfig;

type Point = Stats["series"][number] & { time: number };

// The 30 and 90 day points are whole UTC days, so their dates are read in UTC.
function label(time: number, range: Stats["range"]) {
  const date = new Date(time);
  if (range === "24h")
    return date.toLocaleTimeString(undefined, {
      hour: "2-digit",
      minute: "2-digit",
    });
  return date.toLocaleDateString(undefined, {
    month: "short",
    day: "numeric",
    timeZone: range === "7d" ? undefined : "UTC",
  });
}

function PointDetails({
  active,
  payload,
  range,
}: Partial<TooltipContentProps> & { range: Stats["range"] }) {
  const point = active
    ? (payload?.[0]?.payload as Point | undefined)
    : undefined;
  if (!point) return null;

  return (
    <div className="rounded-lg border bg-background px-2.5 py-1.5 text-xs shadow-md">
      <p className="font-medium">
        {range === "24h" || range === "7d"
          ? formatDateTime(point.at)
          : label(point.time, range)}
      </p>
      <p>{formatMs(point.avgMs)} average</p>
      <p className="text-muted-foreground">
        {point.failures} of {point.checks} checks failed
      </p>
    </div>
  );
}

export function ResponseTimeChart({ stats }: { stats: Stats }) {
  const points: Point[] = stats.series.map((p) => ({
    ...p,
    time: Date.parse(p.at),
  }));

  if (!points.some((p) => p.avgMs !== null)) {
    return (
      <p className="py-12 text-center text-muted-foreground">
        No response times for this period yet.
      </p>
    );
  }

  return (
    <ChartContainer config={config} className="aspect-auto h-64 w-full">
      <LineChart
        data={points}
        accessibilityLayer
        margin={{ left: 8, right: 8, top: 8 }}
      >
        <CartesianGrid vertical={false} />
        <XAxis
          dataKey="time"
          type="number"
          scale="time"
          domain={["dataMin", "dataMax"]}
          tickFormatter={(time: number) => label(time, stats.range)}
          tickLine={false}
          axisLine={false}
          minTickGap={40}
        />
        <YAxis
          width={64}
          tickLine={false}
          axisLine={false}
          tickFormatter={(ms: number) => `${ms} ms`}
        />
        <ChartTooltip
          content={(props) => <PointDetails {...props} range={stats.range} />}
        />
        <Line
          dataKey="avgMs"
          stroke="var(--color-avgMs)"
          strokeWidth={2}
          // A single point has no line to show it.
          dot={points.length === 1}
          isAnimationActive={false}
        />
      </LineChart>
    </ChartContainer>
  );
}
