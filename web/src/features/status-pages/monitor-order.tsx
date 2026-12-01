import { ArrowDownIcon, ArrowUpIcon, XIcon } from "lucide-react";
import { useFieldArray, type UseFormReturn } from "react-hook-form";
import { Button } from "@/components/ui/button";
import { Input } from "@/components/ui/input";
import {
  NativeSelect,
  NativeSelectOption,
} from "@/components/ui/native-select";
import type { Monitor } from "@/lib/types";
import type { StatusPageFormValues } from "./status-page-schema";

type Props = {
  form: UseFormReturn<StatusPageFormValues>;
  monitors: Monitor[];
};

/** Picks the monitors a page shows, and their order. */
export function MonitorOrder({ form, monitors }: Props) {
  const { fields, append, remove, move } = useFieldArray({
    control: form.control,
    name: "monitors",
  });
  const names = new Map(monitors.map((m) => [m.id, m.name]));
  const others = monitors.filter(
    (m) => !fields.some((field) => field.monitorId === m.id),
  );

  return (
    <fieldset className="grid gap-3">
      <legend className="mb-1 text-sm font-medium">
        Monitors on this page
      </legend>
      <p className="text-sm text-muted-foreground">
        Visitors see each name below. They never see URLs, hosts or error
        messages.
      </p>

      {fields.length === 0 ? (
        <p className="text-sm text-muted-foreground">None added yet.</p>
      ) : (
        <ol className="grid gap-2">
          {fields.map((field, index) => {
            const name = names.get(field.monitorId) ?? "Monitor";

            return (
              <li
                key={field.id}
                className="grid gap-2 rounded-lg border p-3 sm:grid-cols-[1fr_auto] sm:items-end"
              >
                <label className="grid min-w-0 gap-1.5 text-sm">
                  <span className="truncate font-medium">
                    {index + 1}. {name}
                  </span>
                  <Input
                    aria-label={`Name shown for ${name}`}
                    placeholder={`Shown as "${name}"`}
                    maxLength={200}
                    {...form.register(`monitors.${index}.displayName`)}
                  />
                </label>
                <div className="flex gap-1">
                  <Button
                    type="button"
                    variant="outline"
                    size="icon"
                    aria-label={`Move ${name} up`}
                    disabled={index === 0}
                    onClick={() => move(index, index - 1)}
                  >
                    <ArrowUpIcon />
                  </Button>
                  <Button
                    type="button"
                    variant="outline"
                    size="icon"
                    aria-label={`Move ${name} down`}
                    disabled={index === fields.length - 1}
                    onClick={() => move(index, index + 1)}
                  >
                    <ArrowDownIcon />
                  </Button>
                  <Button
                    type="button"
                    variant="ghost"
                    size="icon"
                    aria-label={`Remove ${name}`}
                    onClick={() => remove(index)}
                  >
                    <XIcon />
                  </Button>
                </div>
              </li>
            );
          })}
        </ol>
      )}

      {others.length > 0 && (
        <NativeSelect
          className="w-full"
          aria-label="Add a monitor"
          value=""
          onChange={(event) =>
            append(
              { monitorId: event.target.value, displayName: "" },
              { shouldFocus: false },
            )
          }
        >
          <NativeSelectOption value="" hidden>
            Add a monitor…
          </NativeSelectOption>
          {others.map((monitor) => (
            <NativeSelectOption key={monitor.id} value={monitor.id}>
              {monitor.name}
            </NativeSelectOption>
          ))}
        </NativeSelect>
      )}
    </fieldset>
  );
}
