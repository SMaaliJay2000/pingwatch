import { ProblemAlert } from "@/components/problem-alert";
import { Skeleton } from "@/components/ui/skeleton";
import { useChannels, useUsage } from "@/features/monitors/queries";
import { AddChannelForm } from "./add-channel-form";
import { ChannelCard } from "./channel-card";

export function ChannelsPage() {
  const channels = useChannels();
  const usage = useUsage();

  const failed =
    (!channels.data && channels.error) || (!usage.data && usage.error);
  if (failed) {
    return (
      <ProblemAlert
        error={failed}
        onRetry={() => {
          void channels.refetch();
          void usage.refetch();
        }}
      />
    );
  }
  if (!channels.data || !usage.data) {
    return <Skeleton className="h-64 w-full" aria-label="Loading channels" />;
  }

  return (
    <>
      <h1 className="text-2xl font-semibold">Alert channels</h1>
      {channels.data.length === 0 ? (
        <p className="text-muted-foreground">
          No channels yet, so nobody gets alerts.
        </p>
      ) : (
        <ul className="grid gap-3">
          {channels.data.map((channel) => (
            <li key={channel.id}>
              <ChannelCard channel={channel} usage={usage.data} />
            </li>
          ))}
        </ul>
      )}
      <AddChannelForm usage={usage.data} />
    </>
  );
}
