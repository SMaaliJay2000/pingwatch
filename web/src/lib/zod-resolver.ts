import type { FieldErrors, FieldValues, Resolver } from "react-hook-form";
import type { z } from "zod";

// The little of @hookform/resolvers that these forms need: the first message of each field.
export function zodResolver<Input extends FieldValues, Output>(
  schema: z.ZodType<Output, Input>,
): Resolver<Input, unknown, Output> {
  return async (values) => {
    const result = await schema.safeParseAsync(values);
    if (result.success) return { values: result.data, errors: {} };

    const errors: Record<string, { type: string; message: string }> = {};
    for (const issue of result.error.issues) {
      errors[issue.path.join(".")] ??= { type: issue.code, message: issue.message };
    }

    return { values: {}, errors: errors as FieldErrors<Input> };
  };
}