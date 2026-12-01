import { useMutation, useQueryClient } from "@tanstack/react-query";
import { useForm, useWatch } from "react-hook-form";
import { FormField } from "@/components/form-field";
import { ProblemAlert, UpgradePrompt } from "@/components/problem-alert";
import { Button } from "@/components/ui/button";
import { Card, CardContent, CardHeader, CardTitle } from "@/components/ui/card";
import { Input } from "@/components/ui/input";
import {
  NativeSelect,
  NativeSelectOption,
} from "@/components/ui/native-select";
import { api } from "@/lib/api";
import { ApiError } from "@/lib/api-error";
import type { Channel, ChannelType, Usage } from "@/lib/types";
import { zodResolver } from "@/lib/zod-resolver";
import { plansWith, typeNames } from "./channel-info";
import {
  channelSchema,
  emptyChannel,
  toChannelRequest,
  type ChannelFormValues,
} from "./channel-schema";

const types = Object.keys(typeNames) as ChannelType[];

export function AddChannelForm({ usage }: { usage: Usage }) {
  const queryClient = useQueryClient();
  const form = useForm({
    resolver: zodResolver(channelSchema),
    defaultValues: emptyChannel,
  });
  const type = useWatch({ control: form.control, name: "type" });
  const { errors } = form.formState;

  const add = useMutation({
    mutationFn: (values: ChannelFormValues) =>
      api<Channel>("/channels", {
        method: "POST",
        body: toChannelRequest(values),
      }),
    onSuccess: async () => {
      form.reset(emptyChannel);
      await queryClient.invalidateQueries({ queryKey: ["channels"] });
    },
    onError: (error) => {
      if (error instanceof ApiError) {
        for (const [field, message] of Object.entries(error.fieldErrors)) {
          form.setError(field as keyof ChannelFormValues, { message });
        }
      }
    },
  });

  const inPlan = usage.alertChannels.includes(type);

  return (
    <Card>
      <CardHeader>
        <CardTitle>
          <h2>Add a channel</h2>
        </CardTitle>
      </CardHeader>
      <CardContent>
        <form
          className="grid max-w-xl gap-4"
          noValidate
          onSubmit={form.handleSubmit((values) => add.mutate(values))}
        >
          <FormField label="Type" error={errors.type?.message}>
            {(control) => (
              <NativeSelect
                className="w-full"
                {...control}
                {...form.register("type", {
                  // An error about one type means nothing for another.
                  onChange: () => {
                    form.clearErrors();
                    add.reset();
                  },
                })}
              >
                {types.map((value) => (
                  <NativeSelectOption key={value} value={value}>
                    {typeNames[value]}
                    {usage.alertChannels.includes(value)
                      ? ""
                      : ` (${plansWith(value)})`}
                  </NativeSelectOption>
                ))}
              </NativeSelect>
            )}
          </FormField>

          {!inPlan ? (
            <UpgradePrompt
              message={`Your plan doesn't include ${typeNames[type]} alerts.`}
            />
          ) : (
            <>
              {type === "email" ? (
                <FormField
                  key="email"
                  label="Email address"
                  error={errors.email?.message}
                  hint="Anyone but you has to confirm by email before alerts are sent."
                >
                  {(control) => (
                    <Input
                      {...control}
                      type="email"
                      {...form.register("email")}
                    />
                  )}
                </FormField>
              ) : (
                <FormField
                  key="url"
                  label="Webhook URL"
                  error={errors.url?.message}
                  hint={
                    type === "teams"
                      ? "In Teams, open the channel's … menu, choose Workflows, then “Send webhook alerts to a channel”. The workflow must let anyone trigger it."
                      : undefined
                  }
                >
                  {(control) => (
                    <Input
                      {...control}
                      type="url"
                      autoComplete="off"
                      {...form.register("url")}
                    />
                  )}
                </FormField>
              )}
              {type === "webhook" && (
                <FormField
                  label="Signing secret (optional)"
                  error={errors.secret?.message}
                  hint="If set, each request is signed so your server can check it came from us."
                >
                  {(control) => (
                    <Input
                      {...control}
                      type="password"
                      autoComplete="new-password"
                      {...form.register("secret")}
                    />
                  )}
                </FormField>
              )}
              <label className="flex items-center gap-2 text-sm">
                <input
                  type="checkbox"
                  className="size-4 accent-primary"
                  {...form.register("sendReminders")}
                />
                Remind me every hour while a monitor is down
              </label>
              <ProblemAlert error={add.error} />
              <div>
                <Button type="submit" disabled={add.isPending}>
                  {add.isPending ? "Adding…" : "Add channel"}
                </Button>
              </div>
              {add.isSuccess && (
                <p role="status" className="text-sm text-muted-foreground">
                  Channel added. New monitors use it. To use it on a monitor you
                  already have, edit that monitor.
                </p>
              )}
            </>
          )}
        </form>
      </CardContent>
    </Card>
  );
}
