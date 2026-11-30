const WIDTH = 120;
const HEIGHT = 28;
const PAD = 3;

/** Response times of recent checks, oldest first, from zero. A failed check is a red mark. */
export function Sparkline({ values }: { values: (number | null)[] }) {
  if (values.length === 0)
    return <span className="text-muted-foreground">—</span>;

  const times = values.filter((value) => value !== null);
  const max = Math.max(1, ...times);
  const step = (WIDTH - 2 * PAD) / Math.max(1, values.length - 1);
  const x = (index: number) => PAD + index * step;
  const y = (value: number) =>
    HEIGHT - PAD - (value / max) * (HEIGHT - 2 * PAD);

  // A failure breaks the line. A lone point gets a zero-length segment, which draws as a dot.
  const path = values
    .map((value, index) => {
      if (value === null) return "";
      const point = `${x(index)} ${y(value)}`;
      const starts = index === 0 || values[index - 1] === null;
      return starts ? `M ${point} L ${point}` : `L ${point}`;
    })
    .join(" ");

  const failed = values.length - times.length;
  const summary =
    `Last ${values.length} checks: ${failed} failed.` +
    (times.length > 0 ? ` Slowest ${max.toLocaleString()} ms.` : "");

  return (
    <svg
      width={WIDTH}
      height={HEIGHT}
      viewBox={`0 0 ${WIDTH} ${HEIGHT}`}
      role="img"
      aria-label={summary}
    >
      <title>{summary}</title>
      <path
        d={path}
        fill="none"
        strokeWidth={2}
        strokeLinecap="round"
        strokeLinejoin="round"
        className="stroke-[#2a78d6] dark:stroke-[#3987e5]"
      />
      {values.map(
        (value, index) =>
          value === null && (
            <rect
              key={index}
              x={x(index) - 1}
              y={HEIGHT - 10}
              width={2}
              height={8}
              className="fill-destructive"
            />
          ),
      )}
    </svg>
  );
}
