import { useMutation } from "@tanstack/react-query";
import { useForm } from "react-hook-form";
import { Link, useLocation, useNavigate } from "react-router";
import type { z } from "zod";
import { FormField } from "@/components/form-field";
import { ProblemAlert } from "@/components/problem-alert";
import { Button } from "@/components/ui/button";
import { Input } from "@/components/ui/input";
import { signIn } from "@/lib/auth";
import { zodResolver } from "@/lib/zod-resolver";
import { AuthCard } from "./auth-card";
import { loginSchema } from "./schemas";

export function LoginPage() {
  const navigate = useNavigate();
  // Set when a signed-out visitor followed a link into the app, such as one in an alert email.
  const from =
    (useLocation().state as { from?: string } | null)?.from ?? "/app";
  const form = useForm({
    resolver: zodResolver(loginSchema),
    defaultValues: { email: "", password: "" },
  });
  const logIn = useMutation({
    mutationFn: ({ email, password }: z.output<typeof loginSchema>) =>
      signIn(email, password),
    onSuccess: () => navigate(from, { replace: true }),
  });
  const { errors } = form.formState;

  return (
    <AuthCard
      title="Log in"
      footer={
        <>
          <Link className="underline" to="/forgot-password">
            Forgot your password?
          </Link>
          <p>
            New here?{" "}
            <Link className="underline" to="/signup">
              Create an account
            </Link>
          </p>
        </>
      }
    >
      <ProblemAlert error={logIn.error} />
      <form
        className="grid gap-4"
        noValidate
        onSubmit={form.handleSubmit((values) => logIn.mutate(values))}
      >
        <FormField label="Email" error={errors.email?.message}>
          {(control) => (
            <Input
              {...control}
              type="email"
              autoComplete="email"
              {...form.register("email")}
            />
          )}
        </FormField>
        <FormField label="Password" error={errors.password?.message}>
          {(control) => (
            <Input
              {...control}
              type="password"
              autoComplete="current-password"
              {...form.register("password")}
            />
          )}
        </FormField>
        <Button type="submit" disabled={logIn.isPending}>
          {logIn.isPending ? "Logging in…" : "Log in"}
        </Button>
      </form>
    </AuthCard>
  );
}
