import { CircleAlertIcon, SparklesIcon } from "lucide-react";
import { Link } from "react-router";
import { Alert, AlertDescription, AlertTitle } from "@/components/ui/alert";
import { Button } from "@/components/ui/button";
import { ApiError } from "@/lib/api-error";

export function UpgradePrompt({ message }: { message: string }) {
  return (
    <Alert>
      <SparklesIcon />
      <AlertTitle>Upgrade to do this</AlertTitle>
      {/* The button sits at the far end, and drops below the words when space is short. */}
      <AlertDescription className="flex flex-wrap items-center justify-between gap-3">
        <span>{message}</span>
        <Button asChild size="sm">
          <Link to="/app/billing">See plans</Link>
        </Button>
      </AlertDescription>
    </Alert>
  );
}

/** Shows a failed request. A plan limit becomes an upgrade prompt. */
export function ProblemAlert({ error, onRetry }: { error: unknown; onRetry?: () => void }) {
  if (!error) return null;

  if (error instanceof ApiError && error.code === "plan_limit") {
    return <UpgradePrompt message={error.message} />;
  }

  return (
    <Alert variant="destructive">
      <CircleAlertIcon />
      <AlertTitle>{error instanceof Error ? error.message : "Something went wrong."}</AlertTitle>
      {onRetry && (
        <AlertDescription>
          <Button variant="outline" size="sm" className="mt-2" onClick={onRetry}>
            Try again
          </Button>
        </AlertDescription>
      )}
    </Alert>
  );
}