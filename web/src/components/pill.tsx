import type { LucideIcon } from "lucide-react";
import type { ReactNode } from "react";
import { cn } from "@/lib/utils";

const tones = {
  good: "bg-emerald-500/10 text-emerald-800 ring-emerald-600/25 dark:text-emerald-300",
  bad: "bg-red-500/10 text-red-700 ring-red-600/25 dark:text-red-300",
  warn: "bg-amber-500/10 text-amber-800 ring-amber-600/30 dark:text-amber-300",
  quiet: "bg-muted text-muted-foreground ring-foreground/10",
};

type Props = {
  tone: keyof typeof tones;
  icon?: LucideIcon;
  children: ReactNode;
};

/** A state in a word, with an icon, so colour is never the only signal. */
export function Pill({ tone, icon: Icon, children }: Props) {
  return (
    <span
      className={cn(
        "inline-flex h-6 w-fit shrink-0 items-center gap-1.5 rounded-full px-2.5 text-xs font-medium whitespace-nowrap ring-1 ring-inset",
        tones[tone],
      )}
    >
      {Icon && <Icon aria-hidden="true" className="size-3.5" />}
      {children}
    </span>
  );
}
