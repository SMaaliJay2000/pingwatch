import { ActivityIcon } from "lucide-react";
import { cn } from "@/lib/utils";

/** The product's mark and name. */
export function Logo({ className }: { className?: string }) {
  return (
    <span
      className={cn(
        "flex items-center gap-2.5 text-base font-semibold tracking-tight",
        className,
      )}
    >
      <span
        aria-hidden="true"
        className="flex size-8 items-center justify-center rounded-lg bg-primary text-primary-foreground shadow-sm"
      >
        <ActivityIcon className="size-4.5" />
      </span>
      PingWatch
    </span>
  );
}
