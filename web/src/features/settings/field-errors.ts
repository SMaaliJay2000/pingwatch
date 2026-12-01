import type { FieldValues, Path, UseFormReturn } from "react-hook-form";
import { ApiError } from "@/lib/api-error";

const hasFieldErrors = (error: unknown) =>
  error instanceof ApiError && Object.keys(error.fieldErrors).length > 0;

/** Puts the API's complaints under their fields. */
export function showFieldErrors<Input extends FieldValues, Output>(
  form: UseFormReturn<Input, unknown, Output>,
  error: unknown,
) {
  if (!(error instanceof ApiError)) return;
  for (const [field, message] of Object.entries(error.fieldErrors)) {
    form.setError(field as Path<Input>, { message });
  }
}

/** What is left for an alert once the fields have shown theirs. */
export const generalError = (error: unknown) =>
  hasFieldErrors(error) ? null : error;
