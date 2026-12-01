import { BellOffIcon } from "lucide-react";
import { EmptyState } from "@/components/empty-state";
import { PageHeader } from "@/components/page-header";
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
      <PageHeader
        title="Alert channels"
        description="Where you hear that something is down, and that it's back."
      />
      {/* Side by side once there is room: what you have, and adding another. */}
      <div className="grid items-start gap-6 xl:grid-cols-[minmax(0,1fr)_24rem]">
        {channels.data.length === 0 ? (
          <EmptyState
            icon={BellOffIcon}
            title="No channels yet, so nobody gets alerts."
            text="Add one to hear about problems."
          />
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
      </div>
    </>
  );
}
