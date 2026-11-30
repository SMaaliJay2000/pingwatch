// Status colours, never used for anything else. The legend and each bar's
// tooltip say the same in words.
export const dayStyles = {
  none: { label: "No data", color: "bg-muted-foreground/25" },
  good: { label: "No failures", color: "bg-[#0ca30c]" },
  some: { label: "Some failures", color: "bg-[#fab219]" },
  bad: { label: "Under 95% uptime", color: "bg-[#d03b3b]" },
};

export function styleFor(uptime: number | null) {
  if (uptime === null) return dayStyles.none;
  if (uptime >= 100) return dayStyles.good;
  return uptime >= 95 ? dayStyles.some : dayStyles.bad;
}