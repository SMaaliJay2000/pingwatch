import { useMutation, useQueryClient } from "@tanstack/react-query";
import { useForm, useWatch } from "react-hook-form";
import { Link, useNavigate } from "react-router";
import { FormField } from "@/components/form-field";
import { ProblemAlert } from "@/components/problem-alert";
import { Button } from "@/components/ui/button";
import { Card, CardContent, CardHeader, CardTitle } from "@/components/ui/card";
import { Input } from "@/components/ui/input";
import { api } from "@/lib/api";
import { ApiError } from "@/lib/api-error";
import type { Monitor, StatusPage } from "@/lib/types";
import { zodResolver } from "@/lib/zod-resolver";
import { MonitorOrder } from "./monitor-order";
import {
  normalizeSlug,
  statusPageSchema,
  toFormValues,
  toStatusPageRequest,
  withoutPrefix,
  type StatusPageFormValues,
} from "./status-page-schema";

type Props = {
  page?: StatusPage;
  monitors: Monitor[];
  /** The plan has no room for another page. The page above says why. */
  atLimit?: boolean;
  /** The plan includes a domain of the customer's own. */
  canUseDomain: boolean;
};

export function StatusPageForm({
  page,
  monitors,
  atLimit,
  canUseDomain,
}: Props) {
  const navigate = useNavigate();
  const queryClient = useQueryClient();
  const form = useForm({
    resolver: zodResolver(statusPageSchema),
    defaultValues: toFormValues(page),
  });
  const slug = useWatch({ control: form.control, name: "slug" });
  const { errors } = form.formState;

  const save = useMutation({
    mutationFn: (values: StatusPageFormValues) =>
      api<StatusPage>(page ? `/status-pages/${page.id}` : "/status-pages", {
        method: page ? "PUT" : "POST",
        body: toStatusPageRequest(values),
      }),
    onSuccess: async () => {
      await queryClient.invalidateQueries();
      await navigate("/app/status-pages");
    },
    onError: (error) => {
      if (error instanceof ApiError) {
        for (const [field, message] of Object.entries(error.fieldErrors)) {
          form.setError(field as keyof StatusPageFormValues, { message });
        }
      }
    },
  });

  return (
    <form
      className="grid gap-6 xl:grid-cols-2"
      noValidate
      onSubmit={form.handleSubmit((values) => save.mutate(values))}
    >
      <Card>
        <CardHeader>
          <CardTitle>
            <h2>Page details</h2>
          </CardTitle>
        </CardHeader>
        <CardContent className="grid content-start gap-5">
          <FormField label="Title" error={errors.title?.message}>
            {(control) => (
              <Input
                {...control}
                placeholder="Acme"
                {...form.register("title")}
              />
            )}
          </FormField>

          <FormField
            label="Address"
            error={errors.slug?.message}
            hint={
              <>
                <span className="break-all">
                  {window.location.origin}/s/
                  {normalizeSlug(slug) || "your-address"}
                </span>
                {page && " Changing it breaks links you have shared."}
              </>
            }
          >
            {(control) => (
              <div className="flex">
                {/* Hidden from screen readers: the hint below reads the whole link. */}
                <span
                  aria-hidden="true"
                  className="flex items-center rounded-l-lg border border-r-0 border-input bg-muted px-2.5 text-sm text-muted-foreground"
                >
                  /s/
                </span>
                <Input
                  {...control}
                  className="rounded-l-none"
                  placeholder="acme"
                  autoCapitalize="none"
                  autoComplete="off"
                  spellCheck={false}
                  {...form.register("slug", {
                    // "/s/" is already there, so a typed or pasted one is removed.
                    onChange: (event) => {
                      const typed = String(event.target.value);
                      const rest = withoutPrefix(typed);
                      if (rest === typed) return;
                      // Changing the value here makes the form drop its own re-check,
                      // so ask for one if an error is showing.
                      form.setValue("slug", rest.replace(/\/+$/, ""), {
                        shouldValidate: Boolean(errors.slug),
                      });
                    },
                  })}
                />
              </div>
            )}
          </FormField>

          <FormField
            label="Logo URL (optional)"
            error={errors.logoUrl?.message}
            hint="A link to an image that starts with https."
          >
            {(control) => (
              <Input {...control} type="url" {...form.register("logoUrl")} />
            )}
          </FormField>

          <FormField
            label="Your own domain (optional)"
            error={errors.customDomain?.message}
            hint={
              canUseDomain ? (
                <>
                  At your DNS provider, add a CNAME record for this name that
                  points to <code>{window.location.hostname}</code>, then save.
                  Use a name such as status.example.com, not a bare domain. The
                  secure connection is set up the first time someone visits.
                  {page?.customDomain && page.isPublic && (
                    <>
                      {" "}
                      This page is at{" "}
                      <a
                        className="underline"
                        href={`https://${page.customDomain}`}
                        target="_blank"
                        rel="noreferrer"
                      >
                        https://{page.customDomain}
                      </a>
                      .
                    </>
                  )}
                </>
              ) : page?.customDomain ? (
                "Your plan no longer includes your own domain, so visitors aren't served at it. You can take it off."
              ) : (
                "Your own domain is part of the Pro plan."
              )
            }
          >
            {(control) => (
              <Input
                {...control}
                placeholder="status.example.com"
                autoCapitalize="none"
                autoComplete="off"
                spellCheck={false}
                disabled={!canUseDomain && !page?.customDomain}
                {...form.register("customDomain")}
              />
            )}
          </FormField>

          <label className="flex items-center gap-2 text-sm">
            <input
              type="checkbox"
              className="size-4 accent-primary"
              {...form.register("isPublic")}
            />
            Published: anyone with the address can see this page
          </label>
        </CardContent>
      </Card>

      <Card>
        <CardContent>
          <MonitorOrder form={form} monitors={monitors} />
        </CardContent>
      </Card>

      <div className="grid gap-4 xl:col-span-2">
        <ProblemAlert error={save.error} />

        <div className="flex gap-2">
          <Button type="submit" disabled={save.isPending || atLimit}>
            {save.isPending ? "Saving…" : page ? "Save changes" : "Create page"}
          </Button>
          <Button asChild variant="ghost">
            <Link to="/app/status-pages">Cancel</Link>
          </Button>
        </div>
      </div>
    </form>
  );
}
