import { useMutation } from "@tanstack/react-query";
import { useForm } from "react-hook-form";
import { Link } from "react-router";
import type { z } from "zod";
import { FormField } from "@/components/form-field";
import { ProblemAlert } from "@/components/problem-alert";
import { Button } from "@/components/ui/button";
import { Input } from "@/components/ui/input";
import { publicAuthPost } from "@/lib/api";
import { zodResolver } from "@/lib/zod-resolver";
import { AuthCard } from "./auth-card";
import { signupSchema } from "./schemas";

export function SignupPage() {
  const form = useForm({
    resolver: zodResolver(signupSchema),
    defaultValues: { email: "", password: "" },
  });
  const signUp = useMutation({
    mutationFn: (values: z.output<typeof signupSchema>) =>
      publicAuthPost("register", values),
  });
  const { errors } = form.formState;

  if (signUp.isSuccess) {
    return (
      <AuthCard
        title="Check your email"
        description={`We sent a link to ${signUp.variables.email}. Open it to finish signing up.`}
        footer={
          <Link className="underline" to="/login">
            Back to log in
          </Link>
        }
      />
    );
  }

  return (
    <AuthCard
      title="Create your account"
      description="Monitor five sites for free."
      footer={
        <p>
          Already have an account?{" "}
          <Link className="underline" to="/login">
            Log in
          </Link>
        </p>
      }
    >
      <ProblemAlert error={signUp.error} />
      <form
        className="grid gap-4"
        noValidate
        onSubmit={form.handleSubmit((values) => signUp.mutate(values))}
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
        <FormField
          label="Password"
          error={errors.password?.message}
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
        <Button type="submit" disabled={signUp.isPending}>
          {signUp.isPending ? "Creating…" : "Create account"}
        </Button>
        {/* A new tab, so that reading them doesn't clear what has been typed. */}
        <p className="text-center text-xs text-muted-foreground">
          By creating an account you agree to our{" "}
          <Link className="underline" to="/terms" target="_blank">
            terms of service
          </Link>
          . Our{" "}
          <Link className="underline" to="/privacy" target="_blank">
            privacy policy
          </Link>{" "}
          explains how we handle your data.
        </p>
      </form>
    </AuthCard>
  );
}
