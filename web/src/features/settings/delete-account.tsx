import { useMutation } from "@tanstack/react-query";
import { CircleAlertIcon, Trash2Icon } from "lucide-react";
import { useState } from "react";
import { useForm } from "react-hook-form";
import { Link, useNavigate } from "react-router";
import { FormField } from "@/components/form-field";
import { ProblemAlert } from "@/components/problem-alert";
import { Alert, AlertDescription, AlertTitle } from "@/components/ui/alert";
import {
  AlertDialog,
  AlertDialogCancel,
  AlertDialogContent,
  AlertDialogDescription,
  AlertDialogFooter,
  AlertDialogHeader,
  AlertDialogTitle,
  AlertDialogTrigger,
} from "@/components/ui/alert-dialog";
import { Button } from "@/components/ui/button";
import {
  Card,
  CardContent,
  CardDescription,
  CardHeader,
  CardTitle,
} from "@/components/ui/card";
import { Input } from "@/components/ui/input";
import { deleteAccount, endSession } from "@/lib/auth";
import { ApiError } from "@/lib/api-error";
import { zodResolver } from "@/lib/zod-resolver";
import { generalError, showFieldErrors } from "./field-errors";
import { deleteAccountSchema, type DeleteAccountValues } from "./schemas";

/** The API refuses while a subscription would renew, and says what to do. */
function Refusal({ error }: { error: unknown }) {
  if (!(error instanceof ApiError && error.status === 409)) {
    return <ProblemAlert error={error} />;
  }

  return (
    <Alert variant="destructive">
      <CircleAlertIcon />
      <AlertTitle>{error.message}</AlertTitle>
      <AlertDescription>
        <Button asChild variant="outline" size="sm" className="mt-2">
          <Link to="/app/billing">Open Billing</Link>
        </Button>
      </AlertDescription>
    </Alert>
  );
}

export function DeleteAccount() {
  const navigate = useNavigate();
  const [open, setOpen] = useState(false);
  const form = useForm({
    resolver: zodResolver(deleteAccountSchema),
    defaultValues: { password: "" },
  });

  const remove = useMutation({
    mutationFn: ({ password }: DeleteAccountValues) => deleteAccount(password),
    onSuccess: async () => {
      // Leave the signed-in pages first, or ending the session would show the login page.
      // flushSync, because ending the session re-renders at once, and would otherwise do so
      // while the router is still showing the old page.
      await navigate("/", { state: { accountDeleted: true }, flushSync: true });
      endSession();
    },
    onError: (error) => showFieldErrors(form, error),
    gcTime: 0,
  });

  const toggle = (next: boolean) => {
    // Closing while it runs would hide how it ended.
    if (remove.isPending) return;
    setOpen(next);
    form.reset();
    remove.reset();
  };

  return (
    <Card className="ring-destructive/40">
      <CardHeader>
        <CardTitle>
          <h2>Delete account</h2>
        </CardTitle>
        <CardDescription>
          Permanently removes your account and everything in it.
        </CardDescription>
      </CardHeader>
      <CardContent>
        <AlertDialog open={open} onOpenChange={toggle}>
          <AlertDialogTrigger asChild>
            <Button variant="destructive">
              <Trash2Icon />
              Delete account
            </Button>
          </AlertDialogTrigger>
          <AlertDialogContent>
            <AlertDialogHeader>
              <AlertDialogTitle>Delete your account?</AlertDialogTitle>
              <AlertDialogDescription>
                Your monitors, check history, incidents, alert channels and
                status pages are deleted, and the status pages go offline. This
                can't be undone. Copies in backups are removed as the backups
                expire.
              </AlertDialogDescription>
            </AlertDialogHeader>
            <form
              className="grid gap-4"
              noValidate
              onSubmit={form.handleSubmit((values) => remove.mutate(values))}
            >
              <Refusal error={generalError(remove.error)} />
              <FormField
                label="Enter your password to confirm"
                error={form.formState.errors.password?.message}
              >
                {(control) => (
                  <Input
                    {...control}
                    type="password"
                    autoComplete="current-password"
                    {...form.register("password")}
                  />
                )}
              </FormField>
              <AlertDialogFooter>
                <AlertDialogCancel type="button" disabled={remove.isPending}>
                  Cancel
                </AlertDialogCancel>
                {/* A plain button, so the dialog stays open to show a refusal. */}
                <Button
                  type="submit"
                  variant="destructive"
                  disabled={remove.isPending || remove.isSuccess}
                >
                  {remove.isPending ? "Deleting…" : "Delete my account"}
                </Button>
              </AlertDialogFooter>
            </form>
          </AlertDialogContent>
        </AlertDialog>
      </CardContent>
    </Card>
  );
}
