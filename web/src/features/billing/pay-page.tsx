import { useQuery } from "@tanstack/react-query";
import { useState } from "react";
import { Link, useSearchParams } from "react-router";
import { ProblemAlert } from "@/components/problem-alert";
import { AuthCard } from "@/features/auth/auth-card";
import { paddleToken, preparePaddle } from "./paddle";

const billingLink = (
  <Link className="underline" to="/app/billing">
    Go to Billing
  </Link>
);

/**
 * Paddle's default payment link. Its emails send people here, signed in or not, with
 * ?_ptxn= saying what to open, such as a request to update a card.
 */
export function PayPage() {
  const transaction = useSearchParams()[0].get("_ptxn");
  const [done, setDone] = useState(false);
  const checkout = useQuery({
    queryKey: ["pay", transaction],
    queryFn: async () => {
      await preparePaddle(() => setDone(true));
      return true;
    },
    enabled: Boolean(transaction && paddleToken),
    retry: false,
    staleTime: Infinity,
    gcTime: 0,
  });

  if (!transaction) {
    return (
      <AuthCard title="There's nothing to pay here" footer={billingLink} />
    );
  }

  if (!paddleToken) {
    return <AuthCard title="Checkout isn't set up" footer={billingLink} />;
  }

  if (done) {
    return (
      <AuthCard
        title="All done"
        description="Paddle has your payment details. You can close this page."
        footer={billingLink}
      />
    );
  }

  return (
    <AuthCard
      title="Secure checkout"
      description={
        checkout.isError
          ? undefined
          : "Paddle's checkout opens on this page. If you closed it, reload the page."
      }
      footer={billingLink}
    >
      {checkout.isError ? (
        <ProblemAlert
          error={checkout.error}
          onRetry={() => void checkout.refetch()}
        />
      ) : null}
    </AuthCard>
  );
}
