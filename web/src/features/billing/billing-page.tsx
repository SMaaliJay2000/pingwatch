import { useMutation, useQuery, useQueryClient } from "@tanstack/react-query";
import { ExternalLinkIcon, InfoIcon, TriangleAlertIcon } from "lucide-react";
import { useEffect, useState } from "react";
import { ProblemAlert } from "@/components/problem-alert";
import { Alert, AlertDescription, AlertTitle } from "@/components/ui/alert";
import { Button } from "@/components/ui/button";
import { Card, CardContent, CardHeader, CardTitle } from "@/components/ui/card";
import { Skeleton } from "@/components/ui/skeleton";
import { useUsage } from "@/features/monitors/queries";
import { api } from "@/lib/api";
import { formatDateTime } from "@/lib/format";
import type {
  Billing,
  BillingInterval,
  Checkout,
  PlanChoice,
  PlanTier,
} from "@/lib/types";
import { ChangePlanDialog } from "./change-plan-dialog";
import { paddleToken, preparePaddle } from "./paddle";
import { PlanCard } from "./plan-card";
import { historyLength, plans, planTiers } from "./plans";
import { UsageSummary } from "./usage-summary";
import { useTimeZone } from "@/lib/account";

const intervals: { value: BillingInterval; label: string }[] = [
  { value: "monthly", label: "Monthly" },
  { value: "yearly", label: "Yearly, 2 months free" },
];

/** After this long, a confirmation is late. */
const SLOW_MS = 60_000;

const matches = (billing: Billing, choice: PlanChoice) =>
  billing.plan === choice.plan && billing.interval === choice.interval;

function Notice({ title, text }: { title: string; text: string }) {
  return (
    <Alert>
      <TriangleAlertIcon />
      <AlertTitle>{title}</AlertTitle>
      <AlertDescription>{text}</AlertDescription>
    </Alert>
  );
}

export function BillingPage() {
  const queryClient = useQueryClient();
  const timeZone = useTimeZone();
  // The plan someone has just paid for, which Paddle hasn't told the API about yet.
  const [awaiting, setAwaiting] = useState<
    (PlanChoice & { since: number }) | null
  >(null);
  const awaitPlan = (choice: PlanChoice) =>
    setAwaiting({ ...choice, since: Date.now() });
  const [changing, setChanging] = useState<PlanChoice | null>(null);
  const [chosenInterval, setChosenInterval] = useState<BillingInterval | null>(
    null,
  );

  const billing = useQuery({
    queryKey: ["billing"],
    queryFn: () => api<Billing>("/billing"),
    refetchInterval: (query) => {
      const data = query.state.data;
      if (!awaiting || !data || matches(data, awaiting)) return false;
      return Date.now() - awaiting.since > SLOW_MS ? 15_000 : 3_000;
    },
  });
  const usage = useUsage();
  const arrived = Boolean(
    awaiting && billing.data && matches(billing.data, awaiting),
  );

  const late = Boolean(
    awaiting && billing.dataUpdatedAt - awaiting.since > SLOW_MS,
  );

  // The new plan changes limits, monitors and the plan name in the menu.
  useEffect(() => {
    if (arrived) {
      void queryClient.invalidateQueries({
        predicate: (query) => query.queryKey[0] !== "billing",
      });
    }
  }, [arrived, queryClient]);

  const subscribe = useMutation({
    mutationFn: async (choice: PlanChoice) => {
      const paddle = await preparePaddle(() => awaitPlan(choice));
      const checkout = await api<Checkout>("/billing/checkout", {
        method: "POST",
        body: choice,
      });
      paddle.Checkout.open({ transactionId: checkout.transactionId });
    },
  });
  const manage = useMutation({
    mutationFn: () =>
      api<{ url: string }>("/billing/portal", { method: "POST" }),
    // The same tab: a new one opened after waiting would be blocked as a pop-up.
    onSuccess: ({ url }) => window.location.assign(url),
  });

  const failed =
    (!billing.data && billing.error) || (!usage.data && usage.error);
  if (failed) {
    return (
      <ProblemAlert
        error={failed}
        onRetry={() => {
          void billing.refetch();
          void usage.refetch();
        }}
      />
    );
  }
  if (!billing.data || !usage.data) {
    return <Skeleton className="h-96 w-full" aria-label="Loading billing" />;
  }

  const account = billing.data;
  const interval = chosenInterval ?? account.interval ?? "monthly";

  function action(tier: PlanTier) {
    if (tier === "free") {
      return account.plan !== "free" && account.canManage ? (
        <p className="text-sm text-muted-foreground">
          To move to Free, cancel in Manage subscription.
        </p>
      ) : null;
    }

    const name = plans[tier].name;
    const choice = { plan: tier, interval };
    if (matches(account, choice)) return null;

    if (account.canSubscribe) {
      return (
        <Button
          disabled={!paddleToken || subscribe.isPending}
          onClick={() => subscribe.mutate(choice)}
        >
          Subscribe to {name}
        </Button>
      );
    }

    return (
      <Button
        disabled={!account.canChangePlan}
        onClick={() => setChanging(choice)}
      >
        Switch to {name}
        {tier === account.plan ? ` ${interval}` : ""}
      </Button>
    );
  }

  return (
    <>
      <h1 className="text-2xl font-semibold">Billing</h1>

      {!account.enabled && (
        <Notice
          title="Billing isn't set up on this server"
          text="Plans can't be bought here yet."
        />
      )}
      {account.enabled && account.canSubscribe && !paddleToken && (
        <Notice
          title="Checkout isn't set up in this web app"
          text="Plans can't be bought here yet."
        />
      )}
      {account.status === "past_due" && (
        <Notice
          title="Your last payment failed"
          text="Update your payment details in Manage subscription, so you keep your plan."
        />
      )}
      {account.status === "paused" && (
        <Notice
          title="Your subscription is paused"
          text="The account has the Free limits until you resume it in Manage subscription."
        />
      )}
      {account.endsAt && (
        <Notice
          title={`Your subscription ends on ${formatDateTime(account.endsAt, timeZone)}`}
          text="After that the Free limits apply. To stay, keep the subscription in Manage subscription."
        />
      )}

      {awaiting && (
        <Alert>
          <InfoIcon />
          <AlertTitle role="status">
            {arrived
              ? `You are now on ${plans[awaiting.plan].name}.`
              : "Waiting for Paddle to confirm your plan…"}
          </AlertTitle>
          {!arrived && (
            <AlertDescription>
              {late
                ? "This is taking longer than usual. Don't pay again. Come back to this page in a few minutes, and contact support if your plan still hasn't changed."
                : "This usually takes a few seconds. There is no need to pay again."}
            </AlertDescription>
          )}
        </Alert>
      )}

      <Card>
        <CardHeader className="flex flex-wrap items-center justify-between gap-2">
          <CardTitle>
            <h2>
              {plans[account.plan].name} plan
              {account.interval ? `, billed ${account.interval}` : ""}
            </h2>
          </CardTitle>
          {account.canManage && (
            <Button
              variant="outline"
              disabled={manage.isPending}
              onClick={() => manage.mutate()}
            >
              <ExternalLinkIcon />
              Manage subscription
            </Button>
          )}
        </CardHeader>
        <CardContent className="grid gap-3">
          <UsageSummary usage={usage.data} />
          <ProblemAlert error={manage.error} />
        </CardContent>
      </Card>

      <div className="flex flex-wrap items-center justify-between gap-3">
        <h2 className="text-lg font-semibold">Plans</h2>
        <div role="group" aria-label="Billing period" className="flex gap-1">
          {intervals.map(({ value, label }) => (
            <Button
              key={value}
              size="sm"
              variant={interval === value ? "secondary" : "ghost"}
              aria-pressed={interval === value}
              onClick={() => setChosenInterval(value)}
            >
              {label}
            </Button>
          ))}
        </div>
      </div>

      <ProblemAlert error={subscribe.error} />

      <div className="grid gap-4 md:grid-cols-3">
        {planTiers.map((tier) => (
          <PlanCard
            key={tier}
            tier={tier}
            interval={interval}
            current={
              tier === account.plan &&
              (tier === "free" || interval === account.interval)
            }
          >
            {/* Nothing can be bought while a payment is being confirmed. */}
            {account.enabled && (!awaiting || arrived) ? action(tier) : null}
          </PlanCard>
        ))}
      </div>

      <div className="grid gap-2 text-sm text-muted-foreground">
        <p>
          Prices are in US dollars. Paddle sells the subscription and handles
          payment, and tax may be added at checkout.
        </p>
        <p>
          If you cancel, you keep your plan until the end of the period you paid
          for. Then the Free limits apply. If more than {plans.free.monitors}{" "}
          monitors are active, the newest are paused. Check history older than{" "}
          {historyLength(plans.free.retentionDays)} is deleted. Monitors that
          only used webhook, Slack or Discord alerts email you instead.
        </p>
      </div>

      {changing && (
        <ChangePlanDialog
          choice={changing}
          usage={usage.data}
          onClose={() => setChanging(null)}
          onChanged={() => {
            awaitPlan(changing);
            setChanging(null);
          }}
        />
      )}
    </>
  );
}
