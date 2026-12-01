import { CircleCheckIcon, CircleXIcon } from "lucide-react";
import type { ChannelType } from "@/lib/types";

export type TestResult = { success: boolean; error: string | null };

type Props = {
  result: TestResult | undefined;
  type: ChannelType;
  /** What to do next after a test that got through. */
  next?: string;
};

/** How a test of a channel went. */
export function TestOutcome({ result, type, next }: Props) {
  return (
    // Kept on screen so that screen readers hear the result arrive.
    <div role="status" className="text-sm empty:hidden">
      {result && (
        <p className="flex items-start gap-2">
          {result.success ? (
            <CircleCheckIcon className="mt-0.5 size-4 shrink-0 text-emerald-600 dark:text-emerald-400" />
          ) : (
            <CircleXIcon className="mt-0.5 size-4 shrink-0 text-destructive" />
          )}
          <span>
            {!result.success
              ? result.error
              : type === "teams"
                ? // Teams answers before the workflow has run, so it can still fail.
                  "Test alert accepted. Check that it appears in Teams."
                : "Test alert sent."}
            {result.success && next ? ` ${next}` : ""}
          </span>
        </p>
      )}
    </div>
  );
}
