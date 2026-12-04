import { useMutation, useQueryClient } from "@tanstack/react-query";
import {
  ExternalLinkIcon,
  EyeIcon,
  EyeOffIcon,
  GlobeIcon,
  PencilIcon,
  PlusIcon,
} from "lucide-react";
import { Link } from "react-router";
import { ConfirmDelete } from "@/components/confirm-delete";
import { EmptyState } from "@/components/empty-state";
import { PageHeader } from "@/components/page-header";
import { Pill } from "@/components/pill";
import { ProblemAlert } from "@/components/problem-alert";
import { Button } from "@/components/ui/button";
import { Card, CardContent } from "@/components/ui/card";
import { Skeleton } from "@/components/ui/skeleton";
import { api } from "@/lib/api";
import type { StatusPage } from "@/lib/types";
import { useStatusPages } from "./queries";

function StatusPageCard({ page }: { page: StatusPage }) {
  const queryClient = useQueryClient();
  const remove = useMutation({
    mutationFn: () =>
      api<void>(`/status-pages/${page.id}`, { method: "DELETE" }),
    onSuccess: () => queryClient.invalidateQueries(),
  });
  const count = page.monitors.length;

  return (
    <Card size="sm" className="h-full">
      <CardContent className="grid gap-3">
        <div className="flex flex-wrap items-start gap-3">
          <span
            aria-hidden="true"
            className="flex size-10 shrink-0 items-center justify-center rounded-lg bg-primary/10 text-primary dark:bg-primary/25 dark:text-indigo-200"
          >
            <GlobeIcon className="size-4.5" />
          </span>
          <div className="min-w-0 flex-1 basis-40">
            <p className="flex flex-wrap items-center gap-2 font-medium">
              <span className="break-all">{page.title}</span>
              <Pill
                tone={page.isPublic ? "good" : "quiet"}
                icon={page.isPublic ? EyeIcon : EyeOffIcon}
              >
                {page.isPublic ? "Published" : "Hidden"}
              </Pill>
            </p>
            <p className="text-sm break-all text-muted-foreground">
              /s/{page.slug} · {count} {count === 1 ? "monitor" : "monitors"}
            </p>
            {page.customDomain && (
              <p className="text-sm break-all text-muted-foreground">
                Also at {page.customDomain}
              </p>
            )}
          </div>
          <div className="flex w-full flex-wrap gap-2 border-t pt-3">
            {page.isPublic && (
              <Button asChild variant="outline" size="sm">
                <a href={`/s/${page.slug}`} target="_blank" rel="noreferrer">
                  <ExternalLinkIcon />
                  Open
                </a>
              </Button>
            )}
            <Button asChild variant="outline" size="sm">
              <Link
                to={`/app/status-pages/${page.id}/edit`}
                aria-label={`Edit ${page.title}`}
              >
                <PencilIcon />
                Edit
              </Link>
            </Button>
            <ConfirmDelete
              name={page.title}
              description="Its address stops working. Your monitors are kept."
              disabled={remove.isPending}
              onConfirm={() => remove.mutate()}
            />
          </div>
        </div>
        <ProblemAlert error={remove.error} />
      </CardContent>
    </Card>
  );
}

export function StatusPagesPage() {
  const pages = useStatusPages();

  if (pages.isPending) {
    return (
      <Skeleton className="h-64 w-full" aria-label="Loading status pages" />
    );
  }
  if (!pages.data) {
    return (
      <ProblemAlert error={pages.error} onRetry={() => void pages.refetch()} />
    );
  }

  const create = (
    <Button asChild>
      <Link to="/app/status-pages/new">
        <PlusIcon />
        New status page
      </Link>
    </Button>
  );

  return (
    <>
      <PageHeader
        title="Status pages"
        description="Public pages that show your visitors what is working."
      >
        {pages.data.length > 0 && create}
      </PageHeader>

      <ProblemAlert error={pages.error} onRetry={() => void pages.refetch()} />

      {pages.data.length === 0 ? (
        <EmptyState
          icon={GlobeIcon}
          title="No status pages yet"
          text="A status page shows visitors whether your services are up, with 90 days of history."
        >
          {create}
        </EmptyState>
      ) : (
        <>
          <ul className="grid grid-cols-[repeat(auto-fit,minmax(min(100%,28rem),1fr))] gap-3">
            {pages.data.map((page) => (
              <li key={page.id}>
                <StatusPageCard page={page} />
              </li>
            ))}
          </ul>
          <p className="text-sm text-muted-foreground">
            Visitors can take up to 30 seconds to see a change.
          </p>
        </>
      )}
    </>
  );
}
