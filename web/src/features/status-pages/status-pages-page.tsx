import { useMutation, useQueryClient } from "@tanstack/react-query";
import { ExternalLinkIcon, PencilIcon, PlusIcon } from "lucide-react";
import { Link } from "react-router";
import { ConfirmDelete } from "@/components/confirm-delete";
import { ProblemAlert } from "@/components/problem-alert";
import { Badge } from "@/components/ui/badge";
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
    <Card size="sm">
      <CardContent className="grid gap-3">
        <div className="flex flex-wrap items-start justify-between gap-3">
          <div className="min-w-0">
            <p className="flex flex-wrap items-center gap-2 font-medium">
              <span className="break-all">{page.title}</span>
              <Badge variant="outline">
                {page.isPublic ? "Published" : "Hidden"}
              </Badge>
            </p>
            <p className="text-sm break-all text-muted-foreground">
              /s/{page.slug} · {count} {count === 1 ? "monitor" : "monitors"}
            </p>
          </div>
          <div className="flex flex-wrap gap-2">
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

  return (
    <>
      <div className="flex flex-wrap items-center gap-3">
        <h1 className="mr-auto text-2xl font-semibold">Status pages</h1>
        <Button asChild>
          <Link to="/app/status-pages/new">
            <PlusIcon />
            New status page
          </Link>
        </Button>
      </div>

      <ProblemAlert error={pages.error} onRetry={() => void pages.refetch()} />

      {pages.data.length === 0 ? (
        <p className="text-muted-foreground">
          A status page shows visitors whether your services are up, with 90
          days of history.
        </p>
      ) : (
        <>
          <ul className="grid gap-3">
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
