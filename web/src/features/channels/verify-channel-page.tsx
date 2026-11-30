import { useMutation } from "@tanstack/react-query";
import { useSearchParams } from "react-router";
import { ProblemAlert } from "@/components/problem-alert";
import { Button } from "@/components/ui/button";
import { AuthCard } from "@/features/auth/auth-card";
import { publicPost } from "@/lib/api";

/** Opened from the confirmation email, by someone who may have no account. */
export function VerifyChannelPage() {
  const token = useSearchParams()[0].get("token") ?? "";
  const confirm = useMutation({
    mutationFn: () => publicPost("/channels/verify", { token }),
  });

  if (confirm.isSuccess) {
    return (
      <AuthCard
        title="Alerts confirmed"
        description="This address will now get monitoring alerts."
      />
    );
  }

  // Confirming takes a click: some mail scanners open links and run the page.
  return (
    <AuthCard
      title="Receive alerts at this address?"
      description="Someone using PingWatch asked to send monitoring alerts here. If you didn't expect this, close this page and nothing more happens."
    >
      <ProblemAlert error={confirm.error} />
      <Button
        disabled={!token || confirm.isPending}
        onClick={() => confirm.mutate()}
      >
        {confirm.isPending ? "Confirming…" : "Yes, send alerts here"}
      </Button>
    </AuthCard>
  );
}
