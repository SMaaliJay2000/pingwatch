import { useQuery } from "@tanstack/react-query";
import { api } from "@/lib/api";
import { knownTimeZone } from "@/lib/format";
import type { Account } from "@/lib/types";

export function useAccount() {
  return useQuery({
    queryKey: ["account"],
    queryFn: () => api<Account>("/account"),
    // It changes only through the app, which refetches it when it does.
    staleTime: 60_000,
  });
}

/** The zone to show times in: the account's choice, or undefined for this device's. */
export function useTimeZone() {
  return knownTimeZone(useAccount().data?.timeZone);
}
