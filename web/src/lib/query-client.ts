import { QueryClient } from "@tanstack/react-query";
import { ApiError } from "@/lib/api-error";
import { sessionStatus, subscribeToSession } from "@/lib/auth";

export const queryClient = new QueryClient({
  defaultOptions: {
    queries: {
      staleTime: 10_000,
      // The API's own "no" (4xx) won't change by asking again.
      retry: (failures, error) =>
        failures < 2 &&
        !(
          error instanceof ApiError &&
          error.status >= 400 &&
          error.status < 500
        ),
    },
  },
});

// Nothing cached for one person may be shown to the next one on this browser.
subscribeToSession(() => {
  if (sessionStatus() === "signed-out") queryClient.clear();
});
