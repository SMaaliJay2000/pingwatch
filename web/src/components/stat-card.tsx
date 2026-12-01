import type { LucideIcon } from "lucide-react";
import type { ReactNode } from "react";
import { Card, CardContent } from "@/components/ui/card";
import { cn } from "@/lib/utils";

const tones = {
  brand: "bg-primary/10 text-primary dark:bg-primary/25 dark:text-indigo-200",
  good: "bg-emerald-500/10 text-emerald-700 dark:text-emerald-300",
  bad: "bg-red-500/10 text-red-700 dark:text-red-300",
  quiet: "bg-muted text-muted-foreground",
};

type Props = {
  label: string;
  value: ReactNode;
  icon: LucideIcon;
  tone?: keyof typeof tones;
};

/** One headline number. Goes inside a <dl>. */
export function StatCard({ label, value, icon: Icon, tone = "brand" }: Props) {
  return (
    <Card size="sm">
      <CardContent className="flex items-start justify-between gap-3">
        <div className="grid min-w-0 gap-1">
          <dt className="text-sm text-muted-foreground">{label}</dt>
          <dd className="text-2xl font-semibold tracking-tight tabular-nums">
            {value}
          </dd>
        </div>
        <span
          aria-hidden="true"
          className={cn(
            "hidden size-9 shrink-0 items-center justify-center rounded-lg sm:flex",
            tones[tone],
          )}
        >
          <Icon className="size-4.5" />
        </span>
      </CardContent>
    </Card>
  );
}
