import { useMutation, useQueryClient } from "@tanstack/react-query";
import {
  GlobeIcon,
  PlugIcon,
  ShieldCheckIcon,
  TextSearchIcon,
} from "lucide-react";
import { useController, useForm, useWatch } from "react-hook-form";
import { Link, useNavigate } from "react-router";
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
import { formatInterval } from "@/lib/format";
import type { Channel, Monitor, Usage } from "@/lib/types";
import { zodResolver } from "@/lib/zod-resolver";
import { ChannelPicker } from "./channel-picker";
import {
  formField,
  monitorSchema,
  toFormValues,
  toRequest,
  usesUrl,
  type MonitorFormValues,
} from "./monitor-schema";

const intervals = [
  30, 60, 120, 300, 600, 900, 1800, 3600, 21_600, 43_200, 86_400,
];

const types = [
  { value: "http", label: "Website or API (HTTP)", icon: GlobeIcon },
  { value: "keyword", label: "Keyword on a page", icon: TextSearchIcon },
  { value: "tcp", label: "TCP port", icon: PlugIcon },
  { value: "ssl", label: "SSL certificate", icon: ShieldCheckIcon },
];

type Props = {
  monitor?: Monitor;
  channels: Channel[];
  usage: Usage;
  /** The plan has no room for another monitor. The page says why. */
  atLimit?: boolean;
};

export function MonitorForm({ monitor, channels, usage, atLimit }: Props) {
  const navigate = useNavigate();
  const queryClient = useQueryClient();
  const form = useForm({
    resolver: zodResolver(monitorSchema),
    // As on the server, a new monitor starts with every channel.
    defaultValues: toFormValues(
      monitor,
      channels.map((c) => c.id),
    ),
  });
  const [type, intervalSec] = useWatch({
    control: form.control,
    name: ["type", "intervalSec"],
  });
  const { field: channelField } = useController({
    control: form.control,
    name: "channelIds",
  });
  const { errors } = form.formState;

  const save = useMutation({
    mutationFn: (values: MonitorFormValues) =>
      api<Monitor>(monitor ? `/monitors/${monitor.id}` : "/monitors", {
        method: monitor ? "PUT" : "POST",
        body: toRequest(values, channels.length > 0),
      }),
    onSuccess: async (saved) => {
      await queryClient.invalidateQueries();
      await navigate(`/app/monitors/${saved.id}`);
    },
    onError: (error) => {
      if (error instanceof ApiError) {
        for (const [field, message] of Object.entries(error.fieldErrors)) {
          form.setError(formField(field), { message });
        }
      }
    },
  });

  const intervalOptions = [
    ...new Set([...intervals, ...(monitor ? [monitor.intervalSec] : [])]),
  ].sort((a, b) => a - b);
  // Warn as soon as it is picked, until the API has answered with its own prompt.
  const refused =
    save.error instanceof ApiError && save.error.code === "plan_limit";
  const tooFrequent =
    !refused &&
    intervalSec !== "" &&
    Number(intervalSec) < usage.minIntervalSec;

  return (
    <form
      className="grid gap-6 xl:grid-cols-2"
      noValidate
      onSubmit={form.handleSubmit((values) => save.mutate(values))}
    >
      <Card>
        <CardHeader>
          <CardTitle>
            <h2>What to check</h2>
          </CardTitle>
        </CardHeader>
        <CardContent className="grid content-start gap-5">
          {/* Real radio buttons, so the keyboard and screen readers work as usual. */}
          <fieldset className="grid gap-2">
            <legend className="mb-2 text-sm font-medium">Type</legend>
            <div className="grid gap-2 sm:grid-cols-2">
              {types.map(({ value, label, icon: Icon }) => (
                <label
                  key={value}
                  className="flex cursor-pointer items-center gap-3 rounded-lg border border-input p-3 text-sm font-medium transition-colors hover:bg-muted/60 has-checked:border-primary has-checked:bg-primary/5 has-checked:ring-1 has-checked:ring-primary has-focus-visible:ring-3 has-focus-visible:ring-ring/50 dark:has-checked:bg-primary/15"
                >
                  <input
                    type="radio"
                    value={value}
                    className="sr-only"
                    {...form.register("type")}
                  />
                  <Icon
                    aria-hidden="true"
                    className="size-4.5 shrink-0 text-muted-foreground"
                  />
                  {label}
                </label>
              ))}
            </div>
            {errors.type && (
              <p className="text-sm text-destructive">{errors.type.message}</p>
            )}
          </fieldset>

          <FormField label="Name" error={errors.name?.message}>
            {(control) => <Input {...control} {...form.register("name")} />}
          </FormField>

          {usesUrl(type) ? (
            <>
              <FormField label="URL" error={errors.url?.message}>
                {(control) => (
                  <Input
                    {...control}
                    type="url"
                    placeholder="https://example.com"
                    {...form.register("url")}
                  />
                )}
              </FormField>
              <div className="grid gap-5 sm:grid-cols-2">
                <FormField label="Method" error={errors.method?.message}>
                  {(control) => (
                    <NativeSelect
                      className="w-full"
                      {...control}
                      {...form.register("method")}
                    >
                      <NativeSelectOption value="get">GET</NativeSelectOption>
                      <NativeSelectOption
                        value="head"
                        disabled={type === "keyword"}
                      >
                        HEAD
                      </NativeSelectOption>
                      <NativeSelectOption value="post">POST</NativeSelectOption>
                    </NativeSelect>
                  )}
                </FormField>
                <FormField
                  label="Expected status"
                  error={errors.expectedStatus?.message}
                  hint='Such as "200-399" or "200,301".'
                >
                  {(control) => (
                    <Input {...control} {...form.register("expectedStatus")} />
                  )}
                </FormField>
              </div>
            </>
          ) : (
            <div className="grid gap-5 sm:grid-cols-[1fr_8rem]">
              <FormField label="Host" error={errors.host?.message}>
                {(control) => (
                  <Input
                    {...control}
                    placeholder="db.example.com"
                    {...form.register("host")}
                  />
                )}
              </FormField>
              <FormField
                label="Port"
                error={errors.port?.message}
                hint={type === "ssl" ? "443 if empty." : undefined}
              >
                {(control) => (
                  <Input
                    {...control}
                    inputMode="numeric"
                    {...form.register("port")}
                  />
                )}
              </FormField>
            </div>
          )}

          {type === "keyword" && (
            <div className="grid gap-5 sm:grid-cols-[12rem_1fr]">
              <FormField
                label="Up when the page"
                error={errors.keywordMode?.message}
              >
                {(control) => (
                  <NativeSelect
                    className="w-full"
                    {...control}
                    {...form.register("keywordMode")}
                  >
                    <NativeSelectOption value="contains">
                      contains
                    </NativeSelectOption>
                    <NativeSelectOption value="not_contains">
                      does not contain
                    </NativeSelectOption>
                  </NativeSelect>
                )}
              </FormField>
              <FormField
                label="This text"
                error={errors.keyword?.message}
                hint="Letter case matters."
              >
                {(control) => <Input {...control} {...form.register("keyword")} />}
              </FormField>
            </div>
          )}
        </CardContent>
      </Card>

      <Card>
        <CardHeader>
          <CardTitle>
            <h2>How often, and who hears</h2>
          </CardTitle>
        </CardHeader>
        <CardContent className="grid content-start gap-5">
          <div className="grid gap-5 sm:grid-cols-2">
            <FormField label="Check how often" error={errors.intervalSec?.message}>
              {(control) => (
                <NativeSelect
                  className="w-full"
                  {...control}
                  {...form.register("intervalSec")}
                >
                  {!monitor && (
                    <NativeSelectOption value="">
                      Default ({type === "ssl" ? "daily" : "every 5 minutes"})
                    </NativeSelectOption>
                  )}
                  {intervalOptions.map((seconds) => (
                    <NativeSelectOption key={seconds} value={String(seconds)}>
                      {formatInterval(seconds)}
                      {seconds < usage.minIntervalSec ? " (paid plans)" : ""}
                    </NativeSelectOption>
                  ))}
                </NativeSelect>
              )}
            </FormField>
            <FormField
              label="Timeout (seconds)"
              error={errors.timeoutSec?.message}
              hint={`1 to 30. ${type === "tcp" ? 5 : 10} if empty.`}
            >
              {(control) => (
                <Input
                  {...control}
                  inputMode="decimal"
                  {...form.register("timeoutSec")}
                />
              )}
            </FormField>
          </div>

          {tooFrequent && (
            <UpgradePrompt
              message={`Your plan checks ${formatInterval(usage.minIntervalSec).toLowerCase()} at the most.`}
            />
          )}

          {channels.length > 0 ? (
            <ChannelPicker
              channels={channels}
              usage={usage}
              selected={channelField.value}
              onChange={channelField.onChange}
              error={errors.channelIds?.message}
            />
          ) : (
            <p className="text-sm text-muted-foreground">
              {monitor
                ? "This account has no alert channels, so this monitor sends no alerts."
                : "Alerts will go by email to your account's address."}
            </p>
          )}
        </CardContent>
      </Card>

      <div className="grid gap-4 xl:col-span-2">
        <ProblemAlert error={save.error} />

        <div className="flex gap-2">
          <Button type="submit" disabled={save.isPending || atLimit}>
            {save.isPending
              ? "Saving…"
              : monitor
                ? "Save changes"
                : "Create monitor"}
          </Button>
          <Button asChild variant="ghost">
            <Link to={monitor ? `/app/monitors/${monitor.id}` : "/app"}>
              Cancel
            </Link>
          </Button>
        </div>
      </div>
    </form>
  );
}
