import { useMutation, useQueryClient } from "@tanstack/react-query";
import {
  GlobeIcon,
  HeartPulseIcon,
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
import { SegmentedControl } from "@/components/segmented-control";
import { api } from "@/lib/api";
import { useTimeZone } from "@/lib/account";
import { ApiError } from "@/lib/api-error";
import { formatInterval, formatSpan } from "@/lib/format";
import type { Channel, Monitor, Usage } from "@/lib/types";
import { zodResolver } from "@/lib/zod-resolver";
import { ChannelPicker } from "./channel-picker";
import { ScheduleFields } from "./schedule-fields";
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

// How often a job runs: from every minute to every 30 days.
const periods = [
  60, 300, 600, 900, 1800, 3600, 7200, 21_600, 43_200, 86_400, 172_800, 604_800,
  1_209_600, 2_592_000,
];
const graces = [60, 300, 900, 1800, 3600, 21_600, 43_200, 86_400];

const intervalsFor = (type: string) =>
  type === "heartbeat" ? periods : intervals;

/** The usual choices, plus the saved one if it was set some other way. */
const withSaved = (choices: number[], saved: number | null | undefined) =>
  [...new Set([...choices, ...(saved ? [saved] : [])])].sort((a, b) => a - b);

const types = [
  { value: "http", label: "Website or API (HTTP)", icon: GlobeIcon },
  { value: "keyword", label: "Keyword on a page", icon: TextSearchIcon },
  { value: "tcp", label: "TCP port", icon: PlugIcon },
  { value: "ssl", label: "SSL certificate", icon: ShieldCheckIcon },
  { value: "heartbeat", label: "Cron job (heartbeat)", icon: HeartPulseIcon },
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
  const accountZone = useTimeZone();
  const queryClient = useQueryClient();
  const form = useForm({
    resolver: zodResolver(monitorSchema),
    // As on the server, a new monitor starts with every channel.
    defaultValues: toFormValues(
      monitor,
      channels.map((c) => c.id),
      // For a job at set times: the account's zone, or else this device's.
      accountZone ?? Intl.DateTimeFormat().resolvedOptions().timeZone,
    ),
  });
  const [type, intervalSec, schedule] = useWatch({
    control: form.control,
    name: ["type", "intervalSec", "schedule"],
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

  const isHeartbeat = type === "heartbeat";
  const intervalOptions = withSaved(intervalsFor(type), monitor?.intervalSec);
  // A heartbeat can't become another type, or the other way round.
  const typeChoices = monitor
    ? types.filter(
        (t) => (t.value === "heartbeat") === (monitor.type === "heartbeat"),
      )
    : types;
  // Warn as soon as it is picked, until the API has answered with its own prompt.
  const refused =
    save.error instanceof ApiError && save.error.code === "plan_limit";
  const tooFrequent =
    !refused &&
    intervalSec !== "" &&
    Number(intervalSec) < usage.minIntervalSec;

  const graceField = (
    <FormField
      label="Grace time"
      error={errors.graceSec?.message}
      hint="How late a call may be before we alert you. Allow for the job's own run time."
    >
      {(control) => (
        <NativeSelect
          className="w-full"
          {...control}
          {...form.register("graceSec")}
        >
          {!monitor && (
            <NativeSelectOption value="">
              Default (5 minutes)
            </NativeSelectOption>
          )}
          {withSaved(graces, monitor?.graceSec).map((seconds) => (
            <NativeSelectOption key={seconds} value={String(seconds)}>
              {formatSpan(seconds)}
            </NativeSelectOption>
          ))}
        </NativeSelect>
      )}
    </FormField>
  );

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
              {typeChoices.map(({ value, label, icon: Icon }) => (
                <label
                  key={value}
                  className="flex cursor-pointer items-center gap-3 rounded-lg border border-input p-3 text-sm font-medium transition-colors hover:bg-muted/60 has-checked:border-primary has-checked:bg-primary/5 has-checked:ring-1 has-checked:ring-primary has-focus-visible:ring-3 has-focus-visible:ring-ring/50 dark:has-checked:bg-primary/15"
                >
                  <input
                    type="radio"
                    value={value}
                    className="sr-only"
                    {...form.register("type", {
                      // An interval the new type doesn't offer goes back to the default.
                      onChange: () => {
                        const chosen = form.getValues("intervalSec");
                        const offered = intervalsFor(form.getValues("type"));
                        if (chosen && !offered.includes(Number(chosen))) {
                          form.setValue("intervalSec", "");
                        }
                      },
                    })}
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

          {isHeartbeat ? (
            <p className="text-sm text-muted-foreground">
              For backups, scheduled tasks and other jobs we can't reach.{" "}
              {monitor
                ? "The job calls this monitor's private address"
                : "After you save, you get a private address for the job to call"}{" "}
              each time it succeeds. If a call is late, we alert you.{" "}
              <Link to="/app/help#heartbeat" className="underline">
                Read the guide
              </Link>
            </p>
          ) : usesUrl(type) ? (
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
                {(control) => (
                  <Input {...control} {...form.register("keyword")} />
                )}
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
          {isHeartbeat && (
            <SegmentedControl
              label="When the job runs"
              options={[
                { value: "every", label: "Every so often" },
                { value: "times", label: "At set times" },
              ]}
              value={schedule}
              onChange={(value) => {
                form.setValue("schedule", value);
                // An interval means nothing for set times.
                if (value === "times") form.setValue("intervalSec", "");
              }}
            />
          )}

          {isHeartbeat && schedule === "times" ? (
            <ScheduleFields
              form={form}
              savedZone={monitor?.scheduleTimeZone ?? null}
            >
              {graceField}
            </ScheduleFields>
          ) : (
            <div className="grid gap-5 sm:grid-cols-2">
              <FormField
                label={isHeartbeat ? "The job runs" : "Check how often"}
                error={errors.intervalSec?.message}
              >
                {(control) => (
                  <NativeSelect
                    className="w-full"
                    {...control}
                    {...form.register("intervalSec")}
                  >
                    {!monitor && (
                      <NativeSelectOption value="">
                        Default (
                        {type === "ssl" || isHeartbeat
                          ? "daily"
                          : "every 5 minutes"}
                        )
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
              {isHeartbeat ? (
                graceField
              ) : (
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
              )}
            </div>
          )}

          {tooFrequent && (
            <UpgradePrompt
              message={
                isHeartbeat
                  ? `On your plan, a job's schedule must be ${formatSpan(usage.minIntervalSec)} or longer.`
                  : `Your plan checks ${formatInterval(usage.minIntervalSec).toLowerCase()} at the most.`
              }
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
