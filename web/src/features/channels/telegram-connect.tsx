import { useMutation, useQueryClient } from "@tanstack/react-query";
import { ProblemAlert } from "@/components/problem-alert";
import { Button, buttonVariants } from "@/components/ui/button";
import { api } from "@/lib/api";
import type { Channel } from "@/lib/types";

/** Links a Telegram chat to a channel: open the link, press Start, and this page notices. */
export function TelegramConnect({ channel }: { channel: Channel }) {
  const queryClient = useQueryClient();
  const newLink = useMutation({
    mutationFn: () =>
      api<Channel>(`/channels/${channel.id}/telegram-link`, { method: "POST" }),
    onSuccess: () => queryClient.invalidateQueries({ queryKey: ["channels"] }),
  });

  return (
    <div className="grid gap-2 border-t pt-3 text-sm empty:hidden">
      {channel.telegramLink ? (
        <>
          <p role="status">
            Open Telegram and press <strong>Start</strong>. This page updates by
            itself. The link works for 15 minutes.
          </p>
          <div className="flex flex-wrap gap-2">
            <a
              className={buttonVariants({ size: "sm" })}
              href={channel.telegramLink}
              target="_blank"
              rel="noreferrer"
            >
              Open Telegram
            </a>
            {channel.telegramGroupLink && (
              <a
                className={buttonVariants({ variant: "outline", size: "sm" })}
                href={channel.telegramGroupLink}
                target="_blank"
                rel="noreferrer"
              >
                Add to a group
              </a>
            )}
          </div>
        </>
      ) : (
        <div className="flex flex-wrap items-center gap-2">
          <Button
            variant={channel.isVerified ? "ghost" : "default"}
            size="sm"
            disabled={newLink.isPending}
            onClick={() => newLink.mutate()}
          >
            {channel.isVerified
              ? "Connect a different chat"
              : "Connect to Telegram"}
          </Button>
          {!channel.isVerified && (
            <span className="text-muted-foreground">
              Opens a link for you to press Start in Telegram.
            </span>
          )}
        </div>
      )}
      <ProblemAlert error={newLink.error} />
    </div>
  );
}