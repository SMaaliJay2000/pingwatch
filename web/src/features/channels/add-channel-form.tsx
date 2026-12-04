import { useMutation, useQueryClient } from "@tanstack/react-query";
import { SendIcon } from "lucide-react";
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
import { TestOutcome, type TestResult } from "./test-outcome";

const types = Object.keys(typeNames) as ChannelType[];

/** Whether two sets of values would send a test to the same place, in the same way. */
const sameDestination = (a: ChannelFormValues, b: ChannelFormValues) =>
  a.type === b.type &&
  a.email.trim() === b.email.trim() &&
  a.url.trim() === b.url.trim() &&
  a.secret === b.secret;

export function AddChannelForm({ usage }: { usage: Usage }) {
  const queryClient = useQueryClient();
  const form = useForm({
    resolver: zodResolver(channelSchema),
    defaultValues: emptyChannel,
  });
  const [type, email, url, secret, sendReminders] = useWatch({
    control: form.control,
    name: ["type", "email", "url", "secret", "sendReminders"],
  });
  const { errors } = form.formState;

  // The API's complaints go under their fields.
  const showFieldErrors = (error: unknown) => {
    if (error instanceof ApiError) {
      for (const [field, message] of Object.entries(error.fieldErrors)) {
        form.setError(field as keyof ChannelFormValues, { message });
      }
    }
  };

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
    onError: showFieldErrors,
  });
  const test = useMutation({
    mutationFn: (values: ChannelFormValues) =>
      api<TestResult>("/channels/test", {
        method: "POST",
        body: toChannelRequest(values),
      }),
    onError: showFieldErrors,
    // The URL and secret aren't left in the mutation cache.
    gcTime: 0,
  });
  // A result says nothing about values changed since, so it goes when they do.
  const tested =
    test.variables !== undefined &&
    sameDestination(test.variables, {
      type,
      email,
      url,
      secret,
      sendReminders,
    });

  const inPlan = usage.alertChannels.includes(type);
  // Telegram is offered only where the server has a bot for it.
  const offered = types.filter(
    (value) => value !== "telegram" || usage.telegramBot,
  );

  return (
    <Card>
      <CardHeader>
        <CardTitle>
          <h2>Add a channel</h2>
        </CardTitle>
      </CardHeader>
      <CardContent>
        <form
          className="grid gap-4"
          noValidate
          onSubmit={form.handleSubmit((values) => {
            test.reset();
            add.mutate(values);
          })}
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
                    test.reset();
                  },
                })}
              >
                {offered.map((value) => (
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
              ) : type === "telegram" ? (
                <p className="text-sm text-muted-foreground">
                  There is nothing to enter. After you add the channel, press
                  Connect on it and then Start in Telegram. It works for a chat
                  with you or for a group.
                </p>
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
              <ProblemAlert error={add.error ?? (tested ? test.error : null)} />
              <div className="flex flex-wrap gap-2">
                <Button type="submit" disabled={add.isPending}>
                  {add.isPending ? "Adding…" : "Add channel"}
                </Button>
                {/* A Telegram chat can't be tried until it has been linked. */}
                {type !== "telegram" && (
                  <Button
                    type="button"
                    variant="outline"
                    disabled={test.isPending || add.isPending}
                    onClick={form.handleSubmit((values) => {
                      add.reset();
                      test.mutate(values);
                    })}
                  >
                    <SendIcon />
                    {test.isPending ? "Sending…" : "Send test"}
                  </Button>
                )}
              </div>
              <TestOutcome
                result={tested ? test.data : undefined}
                type={type}
                next="Nothing is saved until you add the channel."
              />
              {add.isSuccess && (
                <p role="status" className="text-sm text-muted-foreground">
                  Channel added. New monitors use it. To use it on a monitor you
                  already have, edit that monitor.
                  {type === "telegram" && " Now press Connect on it."}
                </p>
              )}
            </>
          )}
        </form>
      </CardContent>
    </Card>
  );
}
