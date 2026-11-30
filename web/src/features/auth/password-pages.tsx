import { useMutation } from "@tanstack/react-query";
import { useForm } from "react-hook-form";
import { Link, useSearchParams } from "react-router";
import type { z } from "zod";
import { FormField } from "@/components/form-field";
import { ProblemAlert } from "@/components/problem-alert";
import { Button } from "@/components/ui/button";
import { Input } from "@/components/ui/input";
import { publicAuthPost } from "@/lib/api";
import { zodResolver } from "@/lib/zod-resolver";
import { AuthCard } from "./auth-card";
import { forgotPasswordSchema, resetPasswordSchema } from "./schemas";

const backToLogin = (
  <Link className="underline" to="/login">
    Back to log in
  </Link>
);

export function ForgotPasswordPage() {
  const form = useForm({
    resolver: zodResolver(forgotPasswordSchema),
    defaultValues: { email: "" },
  });
  const request = useMutation({
    mutationFn: (values: z.output<typeof forgotPasswordSchema>) =>
      publicAuthPost("forgot-password", values),
  });

  if (request.isSuccess) {
    return (
      <AuthCard
        title="Check your email"
        description="If that address has an account, we sent a link to reset the password."
        footer={backToLogin}
      />
    );
  }

  return (
    <AuthCard
      title="Reset your password"
      description="We'll email you a link."
      footer={backToLogin}
    >
      <ProblemAlert error={request.error} />
      <form
        className="grid gap-4"
        noValidate
        onSubmit={form.handleSubmit((values) => request.mutate(values))}
      >
        <FormField label="Email" error={form.formState.errors.email?.message}>
          {(control) => (
            <Input
              {...control}
              type="email"
              autoComplete="email"
              {...form.register("email")}
            />
          )}
        </FormField>
        <Button type="submit" disabled={request.isPending}>
          {request.isPending ? "Sending…" : "Send the link"}
        </Button>
      </form>
    </AuthCard>
  );
}

export function ResetPasswordPage() {
  const [params] = useSearchParams();
  const email = params.get("email") ?? "";
  const token = params.get("token") ?? "";
  const form = useForm({
    resolver: zodResolver(resetPasswordSchema),
    defaultValues: { password: "" },
  });
  const reset = useMutation({
    mutationFn: ({ password }: z.output<typeof resetPasswordSchema>) =>
      publicAuthPost("reset-password", { email, token, newPassword: password }),
  });
  const newLink = (
    <Link className="underline" to="/forgot-password">
      Get a new link
    </Link>
  );

  if (!email || !token) {
    return <AuthCard title="This link is incomplete" footer={newLink} />;
  }

  if (reset.isSuccess) {
    return (
      <AuthCard
        title="Password changed"
        description="Log in with your new password."
        footer={backToLogin}
      />
    );
  }

  return (
    <AuthCard
      title="Choose a new password"
      description={email}
      footer={newLink}
    >
      <ProblemAlert error={reset.error} />
      <form
        className="grid gap-4"
        noValidate
        onSubmit={form.handleSubmit((values) => reset.mutate(values))}
      >
        <FormField
          label="New password"
          error={form.formState.errors.password?.message}
          hint="At least 10 characters."
        >
          {(control) => (
            <Input
              {...control}
              type="password"
              autoComplete="new-password"
              {...form.register("password")}
            />
          )}
        </FormField>
        <Button type="submit" disabled={reset.isPending}>
          {reset.isPending ? "Saving…" : "Change password"}
        </Button>
      </form>
    </AuthCard>
  );
}
