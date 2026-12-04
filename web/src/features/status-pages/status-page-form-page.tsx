import { useParams } from "react-router";
import { PageHeader } from "@/components/page-header";
import { ProblemAlert, UpgradePrompt } from "@/components/problem-alert";
import { Skeleton } from "@/components/ui/skeleton";
import { useMonitors, useUsage } from "@/features/monitors/queries";
import { useStatusPage } from "./queries";
import { StatusPageForm } from "./status-page-form";

export function StatusPageFormPage() {
  const { id } = useParams();
  const page = useStatusPage(id ?? "", id !== undefined);
  const monitors = useMonitors();
  const usage = useUsage();

  // The form takes its starting values once, so everything must be here first.
  const failed =
    (id && !page.data && page.error) ||
    (!monitors.data && monitors.error) ||
    (!usage.data && usage.error);
  if (failed) return <ProblemAlert error={failed} />;
  if (!monitors.data || !usage.data || (id && !page.data)) {
    return <Skeleton className="h-96 w-full" aria-label="Loading" />;
  }

  const { used, limit } = usage.data.statusPages;
  const atLimit = !id && used >= limit;

  return (
    <>
      <PageHeader
        back={{ to: "/app/status-pages", label: "Status pages" }}
        title={id ? "Edit status page" : "New status page"}
      />
      {atLimit && (
        <div>
          <UpgradePrompt
            message={`Your plan allows ${limit} ${limit === 1 ? "status page" : "status pages"}, and you have ${used}.`}
          />
        </div>
      )}
      <StatusPageForm
        key={id ?? "new"}
        page={page.data}
        monitors={monitors.data}
        atLimit={atLimit}
        canUseDomain={usage.data.customDomain}
      />
    </>
  );
}
