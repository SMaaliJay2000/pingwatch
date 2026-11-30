import { useQuery } from "@tanstack/react-query";
import { api } from "@/lib/api";
import type { StatusPage } from "@/lib/types";

export const useStatusPages = () =>
  useQuery({
    queryKey: ["status-pages"],
    queryFn: () => api<StatusPage[]>("/status-pages"),
  });

export const useStatusPage = (id: string, enabled: boolean) =>
  useQuery({
    queryKey: ["status-pages", id],
    queryFn: () => api<StatusPage>(`/status-pages/${id}`),
    enabled,
  });
