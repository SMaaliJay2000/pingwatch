import type { LucideIcon } from "lucide-react";
import type { ReactNode } from "react";

type Props = {
  icon: LucideIcon;
  title: string;
  text?: ReactNode;
  /** What to do about it, usually one button. */
  children?: ReactNode;
};

/** Stands in for a list that has nothing in it. */
export function EmptyState({ icon: Icon, title, text, children }: Props) {
  return (
    <div className="grid justify-items-center gap-3 rounded-xl border border-dashed bg-card/60 px-6 py-14 text-center">
      <span className="flex size-12 items-center justify-center rounded-full bg-primary/10 text-primary dark:bg-primary/20 dark:text-foreground">
        <Icon aria-hidden="true" className="size-5" />
      </span>
      <div className="grid gap-1">
        <p className="font-semibold">{title}</p>
        {text && (
          <p className="max-w-md text-sm text-pretty text-muted-foreground">
            {text}
          </p>
        )}
      </div>
      {children}
    </div>
  );
}
