import { useQuery } from "@tanstack/react-query";
import { Navigate, Outlet, useLocation } from "react-router";
import { ProblemAlert } from "@/components/problem-alert";
import { refreshSession, useSessionStatus } from "@/lib/auth";

export function RequireAuth() {
  const status = useSessionStatus();
  const { pathname, search } = useLocation();
  // After a page load, the refresh cookie says whether there is still a session.
  const restore = useQuery({
    queryKey: ["session"],
    queryFn: refreshSession,
    enabled: status === "unknown",
    retry: false,
    gcTime: 0,
  });

  if (status === "signed-in") return <Outlet />;
  if (status === "signed-out") return <Navigate to="/login" replace state={{ from: pathname + search }} />;

  return (
    <main className="flex min-h-svh items-center justify-center p-4">
      {restore.error ? (
        <div className="w-full max-w-sm">
          <ProblemAlert error={restore.error} onRetry={() => void restore.refetch()} />
        </div>
      ) : (
        <p role="status" className="text-muted-foreground">Loading…</p>
      )}
    </main>
  );
}