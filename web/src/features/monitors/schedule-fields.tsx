import { PlusIcon, XIcon } from "lucide-react";
import { useMemo, type ReactNode } from "react";
import { useController, type UseFormReturn } from "react-hook-form";
import { FormField } from "@/components/form-field";
import { Button } from "@/components/ui/button";
import { Input } from "@/components/ui/input";
import {
  NativeSelect,
  NativeSelectOption,
} from "@/components/ui/native-select";
import { weekdayName, weekdayOrder } from "@/lib/format";
import type { MonitorFormValues } from "./monitor-schema";

const MAX_TIMES = 4;

/** The zones this browser knows, and the saved one even when it calls it something else. */
function useZones(saved: string | null) {
  return useMemo(
    () =>
      [
        ...new Set([
          "UTC",
          ...Intl.supportedValuesOf("timeZone"),
          ...(saved ? [saved] : []),
        ]),
      ].sort(),
    [saved],
  );
}

const chip =
  "flex cursor-pointer items-center rounded-lg border border-input px-3 py-1.5 text-sm font-medium transition-colors hover:bg-muted/60 has-checked:border-primary has-checked:bg-primary/5 has-checked:ring-1 has-checked:ring-primary has-focus-visible:ring-3 has-focus-visible:ring-ring/50 dark:has-checked:bg-primary/15";

type Props = {
  form: UseFormReturn<MonitorFormValues>;
  /** The zone already saved on the monitor, if any. */
  savedZone: string | null;
  /** Shown beside the time zone. */
  children?: ReactNode;
};

/** For a job that runs at set times: which times, on which days, by which clock. */
export function ScheduleFields({ form, savedZone, children }: Props) {
  const { field: times } = useController({
    control: form.control,
    name: "times",
  });
  const { field: days } = useController({
    control: form.control,
    name: "days",
  });
  const zones = useZones(savedZone);
  const { errors } = form.formState;

  const setTime = (index: number, value: string) =>
    times.onChange(times.value.map((time, i) => (i === index ? value : time)));
  const toggleDay = (day: string, on: boolean) =>
    days.onChange(
      on ? [...days.value, day] : days.value.filter((d) => d !== day),
    );

  return (
    <>
      <fieldset className="grid gap-2">
        <legend className="mb-1 text-sm font-medium">Time the job runs</legend>
        {times.value.map((time, index) => (
          <div key={index} className="flex items-center gap-2">
            <Input
              type="time"
              aria-label={`Time ${index + 1}`}
              aria-invalid={Boolean(errors.times)}
              className="w-40"
              value={time}
              onChange={(event) => setTime(index, event.target.value)}
            />
            {times.value.length > 1 && (
              <Button
                type="button"
                variant="ghost"
                size="icon"
                aria-label={`Remove time ${index + 1}`}
                onClick={() =>
                  times.onChange(times.value.filter((_, i) => i !== index))
                }
              >
                <XIcon />
              </Button>
            )}
          </div>
        ))}
        {times.value.length < MAX_TIMES && (
          <Button
            type="button"
            variant="ghost"
            size="sm"
            className="w-fit"
            onClick={() => times.onChange([...times.value, ""])}
          >
            <PlusIcon />
            Add another time
          </Button>
        )}
        {errors.times && (
          <p role="alert" className="text-sm text-destructive">
            {errors.times.message}
          </p>
        )}
      </fieldset>

      <fieldset className="grid gap-2">
        <legend className="mb-1 text-sm font-medium">On these days</legend>
        <div className="flex flex-wrap gap-2">
          {weekdayOrder.map((day) => (
            <label key={day} className={chip}>
              <input
                type="checkbox"
                className="sr-only"
                checked={days.value.includes(String(day))}
                onChange={(event) =>
                  toggleDay(String(day), event.target.checked)
                }
              />
              {weekdayName(day)}
            </label>
          ))}
        </div>
        <div className="flex gap-1">
          <Button
            type="button"
            variant="ghost"
            size="xs"
            onClick={() => days.onChange(weekdayOrder.map(String))}
          >
            Every day
          </Button>
          <Button
            type="button"
            variant="ghost"
            size="xs"
            onClick={() => days.onChange(["1", "2", "3", "4", "5"])}
          >
            Weekdays
          </Button>
        </div>
        {errors.days && (
          <p role="alert" className="text-sm text-destructive">
            {errors.days.message}
          </p>
        )}
      </fieldset>

      <div className="grid gap-5 sm:grid-cols-2">
        <FormField
          label="Time zone"
          error={errors.timeZone?.message}
          hint="The clock the times above are on, usually the one your server uses."
        >
          {(control) => (
            <NativeSelect
              className="w-full"
              {...control}
              {...form.register("timeZone")}
            >
              {zones.map((zone) => (
                <NativeSelectOption key={zone} value={zone}>
                  {zone.replaceAll("_", " ")}
                </NativeSelectOption>
              ))}
            </NativeSelect>
          )}
        </FormField>
        {children}
      </div>
    </>
  );
}
