import { useMutation, useQueryClient } from "@tanstack/react-query";
import { RadarIcon } from "lucide-react";
import { useForm } from "react-hook-form";
import { Link, useNavigate } from "react-router";
import { z } from "zod";
import { FormField } from "@/components/form-field";
import { ProblemAlert } from "@/components/problem-alert";
import { Button } from "@/components/ui/button";
import {
  Card,
  CardContent,
  CardDescription,
  CardHeader,
} from "@/components/ui/card";
import { Input } from "@/components/ui/input";
import { api } from "@/lib/api";
import { ApiError } from "@/lib/api-error";
import type { Monitor } from "@/lib/types";
import { zodResolver } from "@/lib/zod-resolver";
import { parseWebAddress } from "./web-address";

const schema = z.object({
  address: z.string().transform((value, context) => {
    const url = parseWebAddress(value);
    if (url) return url;
    context.addIssue({
      code: "custom",
      message: "Enter a website address, such as example.com.",
    });
    return z.NEVER;
  }),
});

/** The first monitor, from nothing but an address. The API fills in the rest, email alert included. */
export function Onboarding() {
  const navigate = useNavigate();
  const queryClient = useQueryClient();
  const form = useForm({
    resolver: zodResolver(schema),
    defaultValues: { address: "" },
  });
  const create = useMutation({
    mutationFn: ({ address }: z.output<typeof schema>) =>
      api<Monitor>("/monitors", {
        method: "POST",
        body: { name: address.hostname, type: "http", url: address.href },
      }),
    onSuccess: async (monitor) => {
      await queryClient.invalidateQueries();
      await navigate(`/app/monitors/${monitor.id}`);
    },
  });
  const serverError =
    create.error instanceof ApiError ? create.error.fieldErrors.url : undefined;

  return (
    <Card className="mx-auto w-full max-w-lg sm:mt-6">
      <CardHeader className="justify-items-center text-center">
        <span className="mb-2 flex size-12 items-center justify-center rounded-full bg-primary/10 text-primary dark:bg-primary/25 dark:text-indigo-200">
          <RadarIcon aria-hidden="true" className="size-5" />
        </span>
        <h2 className="text-lg font-semibold">Add your first monitor</h2>
        <CardDescription>
          Enter a website. We'll check it and alert you if it goes down.
        </CardDescription>
      </CardHeader>
      <CardContent className="grid gap-4">
        <ProblemAlert error={serverError ? null : create.error} />
        <form
          className="grid gap-4"
          noValidate
          onSubmit={form.handleSubmit((values) => create.mutate(values))}
        >
          <FormField
            label="Website address"
            error={form.formState.errors.address?.message ?? serverError}
          >
            {(control) => (
              <Input
                {...control}
                inputMode="url"
                placeholder="example.com"
                autoFocus
                {...form.register("address")}
              />
            )}
          </FormField>
          <Button type="submit" disabled={create.isPending}>
            {create.isPending ? "Adding…" : "Start monitoring"}
          </Button>
        </form>
        <p className="text-sm text-muted-foreground">
          Need to watch a port, keyword, certificate or cron job?{" "}
          <Link className="underline" to="/app/monitors/new">
            Set one up in full
          </Link>
          .
        </p>
      </CardContent>
    </Card>
  );
}
