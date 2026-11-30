import { useMutation, useQueryClient } from "@tanstack/react-query";
import { useForm, useWatch } from "react-hook-form";
import { Link, useNavigate } from "react-router";
import { FormField } from "@/components/form-field";
import { ProblemAlert } from "@/components/problem-alert";
import { Button } from "@/components/ui/button";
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
};

export function StatusPageForm({ page, monitors, atLimit }: Props) {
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
      className="grid max-w-xl gap-5"
      noValidate
      onSubmit={form.handleSubmit((values) => save.mutate(values))}
    >
      <FormField label="Title" error={errors.title?.message}>
        {(control) => (
          <Input {...control} placeholder="Acme" {...form.register("title")} />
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

      <MonitorOrder form={form} monitors={monitors} />

      <label className="flex items-center gap-2 text-sm">
        <input
          type="checkbox"
          className="size-4 accent-primary"
          {...form.register("isPublic")}
        />
        Published: anyone with the address can see this page
      </label>

      <ProblemAlert error={save.error} />

      <div className="flex gap-2">
        <Button type="submit" disabled={save.isPending || atLimit}>
          {save.isPending ? "Saving…" : page ? "Save changes" : "Create page"}
        </Button>
        <Button asChild variant="ghost">
          <Link to="/app/status-pages">Cancel</Link>
        </Button>
      </div>
    </form>
  );
}
