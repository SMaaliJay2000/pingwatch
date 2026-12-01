import { useMutation, useQueryClient } from "@tanstack/react-query";
import { useMemo } from "react";
import { useForm } from "react-hook-form";
import { FormField } from "@/components/form-field";
import { ProblemAlert } from "@/components/problem-alert";
import { Button } from "@/components/ui/button";
import { Card, CardContent, CardHeader, CardTitle } from "@/components/ui/card";
import { Input } from "@/components/ui/input";
import {
  NativeSelect,
  NativeSelectOption,
} from "@/components/ui/native-select";
import { api } from "@/lib/api";
import type { Account } from "@/lib/types";
import { zodResolver } from "@/lib/zod-resolver";
import { generalError, showFieldErrors } from "./field-errors";
import { profileSchema, type ProfileValues } from "./schemas";

export function ProfileForm({ account }: { account: Account }) {
  const queryClient = useQueryClient();
  const form = useForm({
    resolver: zodResolver(profileSchema),
    defaultValues: {
      name: account.name,
      timeZone: account.timeZone ?? "",
    },
  });
  const { errors } = form.formState;

  // The saved zone stays listed even when this browser calls it something else.
  const zones = useMemo(
    () =>
      [
        ...new Set([
          "UTC",
          ...Intl.supportedValuesOf("timeZone"),
          ...(account.timeZone ? [account.timeZone] : []),
        ]),
      ].sort(),
    [account.timeZone],
  );

  const save = useMutation({
    mutationFn: (values: ProfileValues) =>
      api("/account", { method: "PUT", body: values }),
    onSuccess: async (_, values) => {
      form.reset(values);
      await queryClient.invalidateQueries({ queryKey: ["account"] });
    },
    onError: (error) => showFieldErrors(form, error),
  });

  return (
    <Card>
      <CardHeader>
        <CardTitle>
          <h2>Profile</h2>
        </CardTitle>
      </CardHeader>
      <CardContent>
        <form
          className="grid max-w-xl gap-4"
          noValidate
          onSubmit={form.handleSubmit((values) => save.mutate(values))}
        >
          <ProblemAlert error={generalError(save.error)} />
          <FormField label="Account name" error={errors.name?.message}>
            {(control) => (
              <Input
                {...control}
                autoComplete="organization"
                {...form.register("name")}
              />
            )}
          </FormField>
          <FormField
            label="Email"
            hint="You sign in with this address. It can't be changed."
          >
            {(control) => (
              <Input {...control} readOnly value={account.email ?? ""} />
            )}
          </FormField>
          <FormField
            label="Time zone"
            error={errors.timeZone?.message}
            hint="For times in this dashboard and in email, Slack and Discord alerts. Webhooks and daily uptime stay in UTC."
          >
            {(control) => (
              <NativeSelect
                className="w-full"
                {...control}
                {...form.register("timeZone")}
              >
                <NativeSelectOption value="">
                  Automatic (this device here, UTC in alerts)
                </NativeSelectOption>
                {zones.map((zone) => (
                  <NativeSelectOption key={zone} value={zone}>
                    {zone.replaceAll("_", " ")}
                  </NativeSelectOption>
                ))}
              </NativeSelect>
            )}
          </FormField>
          <div className="flex items-center gap-3">
            <Button type="submit" disabled={save.isPending}>
              {save.isPending ? "Saving…" : "Save profile"}
            </Button>
            {/* Always present, so screen readers announce the text when it appears. */}
            <p role="status" className="text-sm text-muted-foreground">
              {save.isSuccess && !form.formState.isDirty ? "Saved." : ""}
            </p>
          </div>
        </form>
      </CardContent>
    </Card>
  );
}
