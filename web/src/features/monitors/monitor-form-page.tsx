import { useParams } from "react-router";
import { ProblemAlert, UpgradePrompt } from "@/components/problem-alert";
import { Skeleton } from "@/components/ui/skeleton";
import { MonitorForm } from "./monitor-form";
import { useChannels, useMonitor, useUsage } from "./queries";

export function MonitorFormPage() {
  const { id } = useParams();
  const monitor = useMonitor(id ?? "", id !== undefined);
  const channels = useChannels();
  const usage = useUsage();

  // The form takes its starting values once, so everything must be here first.
  const failed =
    (id && !monitor.data && monitor.error) ||
    (!channels.data && channels.error) ||
    (!usage.data && usage.error);
  if (failed) return <ProblemAlert error={failed} />;
  if (!channels.data || !usage.data || (id && !monitor.data)) {
    return <Skeleton className="h-96 w-full max-w-xl" aria-label="Loading" />;
  }

  const { used, limit } = usage.data.monitors;
  const atLimit = !id && used >= limit;

  return (
    <>
      <h1 className="text-2xl font-semibold">
        {id ? "Edit monitor" : "New monitor"}
      </h1>
      {atLimit && (
        <div className="max-w-xl">
          <UpgradePrompt
            message={`Your plan allows ${limit} monitors, and you have ${used}.`}
          />
        </div>
      )}
      <MonitorForm
        key={id ?? "new"}
        monitor={monitor.data}
        channels={channels.data}
        usage={usage.data}
        atLimit={atLimit}
      />
    </>
  );
}
