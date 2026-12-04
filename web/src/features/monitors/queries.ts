import { useQuery } from "@tanstack/react-query";
import { api } from "@/lib/api";
import type { Channel, Monitor, Usage } from "@/lib/types";

/** SPEC section 9: the dashboard refreshes every 30 seconds. */
export const POLL_MS = 30_000;

export const useMonitors = () =>
  useQuery({
    queryKey: ["monitors"],
    queryFn: () => api<Monitor[]>("/monitors"),
    refetchInterval: POLL_MS,
  });

export const useMonitor = (id: string, enabled = true) =>
  useQuery({
    queryKey: ["monitors", id],
    queryFn: () => api<Monitor>(`/monitors/${id}`),
    enabled,
    // A new monitor is checked within seconds, so look again soon.
    refetchInterval: (query) =>
      query.state.data?.status === "pending" ? 3_000 : POLL_MS,
  });

export const useUsage = () =>
  useQuery({
    queryKey: ["usage"],
    queryFn: () => api<Usage>("/account/usage"),
  });

export const useChannels = () =>
  useQuery({
    queryKey: ["channels"],
    queryFn: () => api<Channel[]>("/channels"),
    // While a Telegram link is open, the person is pressing Start in the other app.
    refetchInterval: (query) =>
      query.state.data?.some((channel) => channel.telegramLink !== null)
        ? 3_000
        : false,
  });
