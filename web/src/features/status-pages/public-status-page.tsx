import { useQuery } from "@tanstack/react-query";
import {
  CircleCheckIcon,
  CircleDashedIcon,
  CircleXIcon,
  TriangleAlertIcon,
} from "lucide-react";
import { useEffect } from "react";
import { useParams } from "react-router";
import { ProblemAlert } from "@/components/problem-alert";
import { ThemeToggle } from "@/components/theme-toggle";
import { Skeleton } from "@/components/ui/skeleton";
import { StatusBadge } from "@/features/monitors/status-badge";
import { publicGet } from "@/lib/api";
import { ApiError } from "@/lib/api-error";
import { formatDateTime, formatDuration, formatUptime } from "@/lib/format";
import type { OverallStatus, PublicStatus } from "@/lib/types";
import { dayStyles } from "./day-styles";
import { UptimeBars } from "./uptime-bars";

const banners: Record<
  OverallStatus,
  { text: string; icon: typeof CircleCheckIcon; box: string; iconColor: string }
> = {
  operational: {
    text: "All systems operational",
    icon: CircleCheckIcon,
    box: "border-[#0ca30c]/40 bg-[#0ca30c]/10",
    iconColor: "text-[#0ca30c]",
  },
  partial_outage: {
    text: "Some systems are down",
    icon: TriangleAlertIcon,
    box: "border-[#fab219]/50 bg-[#fab219]/10",
    iconColor: "text-[#fab219]",
  },
  major_outage: {
    text: "All systems are down",
    icon: CircleXIcon,
    box: "border-[#d03b3b]/45 bg-[#d03b3b]/10",
    iconColor: "text-[#d03b3b]",
  },
  unknown: {
    text: "Status isn't known yet",
    icon: CircleDashedIcon,
    box: "border-border bg-muted",
    iconColor: "text-muted-foreground",
  },
};

// Set here rather than with a <title> element, which would only be added after
// the one in index.html, and browsers use the first.
function useDocumentTitle(title: string) {
  useEffect(() => {
    const previous = document.title;
    document.title = title;
    return () => {
      document.title = previous;
    };
  }, [title]);
}

/** The page anyone can visit. It never asks for, or uses, a login. */
export function PublicStatusPage() {
  const { slug = "" } = useParams();

  return (
    <PublicStatusView
      queryKey={["public-status", slug]}
      path={`/public/status/${encodeURIComponent(slug)}`}
    />
  );
}

/** The same page, found by the customer's own domain it is shown at. */
export function HostStatusPage({ host }: { host: string }) {
  return (
    <PublicStatusView
      queryKey={["public-status-host", host]}
      path={`/public/status/host/${encodeURIComponent(host)}`}
    />
  );
}

function PublicStatusView({
  queryKey,
  path,
}: {
  queryKey: string[];
  path: string;
}) {
  const status = useQuery({
    queryKey,
    queryFn: () => publicGet<PublicStatus>(path),
    refetchInterval: 60_000,
  });
  const missing =
    status.error instanceof ApiError && status.error.status === 404;
  const page = missing ? undefined : status.data;

  useDocumentTitle(
    missing
      ? "Status page not found"
      : page
        ? `${page.title} status`
        : "Status",
  );

  if (missing) {
    return (
      <main className="flex min-h-svh flex-col items-center justify-center gap-2 p-4 text-center">
        <meta name="robots" content="noindex" />
        <h1 className="text-2xl font-semibold">Status page not found</h1>
        <p className="text-muted-foreground">
          Check the address. The page may have been removed.
        </p>
      </main>
    );
  }

  if (!page) {
    return (
      <main className="grid w-full gap-4 p-4 md:p-6">
        {status.isPending ? (
          <Skeleton className="h-96 w-full" aria-label="Loading the status" />
        ) : (
          <ProblemAlert
            error={status.error}
            onRetry={() => void status.refetch()}
          />
        )}
      </main>
    );
  }

  return <Status page={page} stale={status.isError} />;
}

function Status({ page, stale }: { page: PublicStatus; stale: boolean }) {
  const banner = banners[page.overall];
  const BannerIcon = banner.icon;
  const description = `Current status and 90 days of uptime for ${page.title}.`;

  return (
    <div className="grid w-full gap-6 p-4 md:px-6 md:py-8">
      <meta name="description" content={description} />
      <meta property="og:title" content={`${page.title} status`} />
      <meta property="og:description" content={description} />
      <meta property="og:type" content="website" />

      <header className="flex items-center gap-3">
        {page.logoUrl && (
          <img
            src={page.logoUrl}
            alt=""
            referrerPolicy="no-referrer"
            className="max-h-10 max-w-40 object-contain"
          />
        )}
        <h1 className="mr-auto min-w-0 text-2xl font-semibold break-words">
          {page.title}
        </h1>
        <ThemeToggle />
      </header>

      <main className="grid gap-6">
        <div
          role="status"
          className={`flex items-center gap-4 rounded-2xl border p-5 text-lg font-semibold sm:text-xl ${banner.box}`}
        >
          <span className="flex size-11 shrink-0 items-center justify-center rounded-full bg-card shadow-xs">
            <BannerIcon className={`size-6 ${banner.iconColor}`} />
          </span>
          {banner.text}
        </div>

        {stale && (
          <p className="text-sm text-muted-foreground">
            This couldn't be refreshed, so it may be out of date.
          </p>
        )}

        {page.monitors.length > 0 && (
          <section className="grid gap-3" aria-label="Services">
            <div className="grid divide-y rounded-xl bg-card shadow-xs ring-1 ring-foreground/8">
              {page.monitors.map((monitor, index) => (
                // Two services may share a name, so the position is the key.
                <div key={index} className="grid gap-2.5 p-4 sm:px-5">
                  <div className="flex items-center justify-between gap-3">
                    <h2 className="min-w-0 truncate font-medium">
                      {monitor.name}
                    </h2>
                    <StatusBadge status={monitor.status} />
                  </div>
                  <UptimeBars
                    name={monitor.name}
                    days={monitor.days}
                    firstDay={page.firstDay}
                  />
                  <div className="flex justify-between gap-2 text-xs text-muted-foreground">
                    <span>90 days ago</span>
                    <span>
                      {monitor.uptime90d === null
                        ? "No data yet"
                        : `${formatUptime(monitor.uptime90d)} uptime`}
                    </span>
                    <span>Today</span>
                  </div>
                </div>
              ))}
            </div>
            <ul className="flex flex-wrap gap-x-4 gap-y-1 text-xs text-muted-foreground">
              {Object.values(dayStyles).map((style) => (
                <li key={style.label} className="flex items-center gap-1.5">
                  <span className={`size-2.5 rounded-[2px] ${style.color}`} />
                  {style.label}
                </li>
              ))}
            </ul>
          </section>
        )}

        <section className="grid gap-3">
          <h2 className="text-lg font-semibold">Recent incidents</h2>
          {page.incidents.length === 0 ? (
            <p className="text-muted-foreground">
              No incidents in the last 90 days.
            </p>
          ) : (
            <ul className="grid gap-2">
              {page.incidents.map((incident, index) => (
                <li
                  key={index}
                  className={`rounded-xl border-l-4 bg-card p-4 shadow-xs ring-1 ring-foreground/8 ${incident.resolvedAt ? "border-l-[#0ca30c]" : "border-l-[#d03b3b]"}`}
                >
                  <p className="font-medium break-words">
                    {incident.monitorName}{" "}
                    {incident.resolvedAt ? "was down" : "is down"}
                  </p>
                  <p className="text-sm text-muted-foreground">
                    {formatDateTime(incident.startedAt)}
                    {incident.durationSec === null
                      ? ", still going on"
                      : `, for ${formatDuration(incident.durationSec)}`}
                  </p>
                </li>
              ))}
            </ul>
          )}
        </section>
      </main>

      <footer className="border-t pt-4 text-xs text-muted-foreground">
        Updated {formatDateTime(page.updatedAt)}. Days are counted in UTC.
        Powered by PingWatch.
      </footer>
    </div>
  );
}
