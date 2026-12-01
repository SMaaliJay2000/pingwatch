import { useMutation } from "@tanstack/react-query";
import { useForm } from "react-hook-form";
import { FormField } from "@/components/form-field";
import { ProblemAlert } from "@/components/problem-alert";
import { Button } from "@/components/ui/button";
import {
  Card,
  CardContent,
  CardDescription,
  CardHeader,
  CardTitle,
} from "@/components/ui/card";
import { Input } from "@/components/ui/input";
import { changePassword } from "@/lib/auth";
import { zodResolver } from "@/lib/zod-resolver";
import { generalError, showFieldErrors } from "./field-errors";
import { passwordSchema, type PasswordValues } from "./schemas";

const empty: PasswordValues = {
  currentPassword: "",
  newPassword: "",
  confirmPassword: "",
};

export function PasswordForm({ email }: { email: string }) {
  const form = useForm({
    resolver: zodResolver(passwordSchema),
    defaultValues: empty,
  });
  const { errors } = form.formState;

  const change = useMutation({
    mutationFn: ({ currentPassword, newPassword }: PasswordValues) =>
      changePassword(currentPassword, newPassword),
    onSuccess: () => form.reset(empty),
    onError: (error) => showFieldErrors(form, error),
    // The passwords aren't left in the mutation cache.
    gcTime: 0,
  });

  return (
    <Card>
      <CardHeader>
        <CardTitle>
          <h2>Password</h2>
        </CardTitle>
        <CardDescription>
          Changing it signs you out on your other devices within 15 minutes.
        </CardDescription>
      </CardHeader>
      <CardContent>
        <form
          className="grid max-w-xl gap-4"
          noValidate
          onSubmit={form.handleSubmit((values) => change.mutate(values))}
        >
          <ProblemAlert error={generalError(change.error)} />
          {/* Lets password managers know whose password this is. */}
          <input
            type="email"
            autoComplete="username"
            value={email}
            readOnly
            hidden
          />
          <FormField
            label="Current password"
            error={errors.currentPassword?.message}
          >
            {(control) => (
              <Input
                {...control}
                type="password"
                autoComplete="current-password"
                {...form.register("currentPassword")}
              />
            )}
          </FormField>
          <FormField
            label="New password"
            error={errors.newPassword?.message}
            hint="At least 10 characters."
          >
            {(control) => (
              <Input
                {...control}
                type="password"
                autoComplete="new-password"
                {...form.register("newPassword")}
              />
            )}
          </FormField>
          <FormField
            label="New password again"
            error={errors.confirmPassword?.message}
          >
            {(control) => (
              <Input
                {...control}
                type="password"
                autoComplete="new-password"
                {...form.register("confirmPassword")}
              />
            )}
          </FormField>
          <div className="flex items-center gap-3">
            <Button type="submit" disabled={change.isPending}>
              {change.isPending ? "Changing…" : "Change password"}
            </Button>
            <p role="status" className="text-sm text-muted-foreground">
              {change.isSuccess && !form.formState.isDirty
                ? "Password changed."
                : ""}
            </p>
          </div>
        </form>
      </CardContent>
    </Card>
  );
}
