import { useMutation, useQuery } from "@tanstack/react-query";
import { ProblemAlert } from "@/components/problem-alert";
import {
  AlertDialog,
  AlertDialogCancel,
  AlertDialogContent,
  AlertDialogDescription,
  AlertDialogFooter,
  AlertDialogHeader,
  AlertDialogTitle,
} from "@/components/ui/alert-dialog";
import { Button } from "@/components/ui/button";
import { api } from "@/lib/api";
import type { ChangePreview, PlanChoice, Usage } from "@/lib/types";
import {
  checkFrequency,
  formatMoney,
  historyLength,
  periodNames,
  plans,
} from "./plans";

type Props = {
  choice: PlanChoice;
  usage: Usage;
  onClose: () => void;
  onChanged: () => void;
};

/** What a smaller plan takes away, so nobody is surprised by it. */
function losses(choice: PlanChoice, usage: Usage) {
  const next = plans[choice.plan];
  if (next.rank >= plans[usage.plan].rank) return [];

  return [
    usage.monitors.used > next.monitors &&
      `You have ${usage.monitors.used} monitors. If more than ${next.monitors} are active, the newest ones will be paused.`,
    next.retentionDays < usage.retentionDays &&
      `Check history older than ${historyLength(next.retentionDays)} will be deleted at the next nightly cleanup. Daily uptime totals are kept.`,
    `Checks will run no more often than ${checkFrequency(next.minIntervalSec)}.`,
    // Only Pro has Teams, so any smaller plan loses it.
    usage.alertChannels.includes("teams") &&
      "Microsoft Teams alerts will stop. Monitors with no other alerts will email you instead.",
  ].filter((line) => line !== false);
}

function priceText({ action, amount, currencyCode }: ChangePreview) {
  if (amount === 0) return "There is nothing to pay now.";

  const money = formatMoney(amount, currencyCode);
  return action === "credit"
    ? `You get a credit of ${money} from this change.`
    : `You will be charged ${money} now.`;
}

/** Shows what a change costs, as Paddle works it out, before anything is charged. */
export function ChangePlanDialog({ choice, usage, onClose, onChanged }: Props) {
  const preview = useQuery({
    queryKey: ["billing-preview", choice.plan, choice.interval],
    queryFn: () =>
      api<ChangePreview>("/billing/change/preview", {
        method: "POST",
        body: choice,
      }),
    // A price is only good for the moment it is shown.
    gcTime: 0,
    staleTime: Infinity,
    retry: false,
  });
  const change = useMutation({
    mutationFn: () =>
      api<void>("/billing/change", { method: "POST", body: choice }),
    onSuccess: onChanged,
  });
  const plan = plans[choice.plan];

  return (
    <AlertDialog open onOpenChange={(open) => !open && onClose()}>
      <AlertDialogContent>
        <AlertDialogHeader>
          <AlertDialogTitle>
            Switch to {plan.name}, billed {choice.interval}?
          </AlertDialogTitle>
          <AlertDialogDescription>
            After this change the plan is ${plan.price[choice.interval]} per{" "}
            {periodNames[choice.interval]}, plus any tax.
          </AlertDialogDescription>
        </AlertDialogHeader>

        <div className="grid gap-3 text-sm">
          <p role="status" className="font-medium">
            {preview.data
              ? priceText(preview.data)
              : preview.isPending
                ? "Working out the price…"
                : ""}
          </p>
          {losses(choice, usage).length > 0 && (
            <ul className="grid list-disc gap-1 pl-5">
              {losses(choice, usage).map((line) => (
                <li key={line}>{line}</li>
              ))}
            </ul>
          )}
          <ProblemAlert error={preview.error ?? change.error} />
        </div>

        <AlertDialogFooter>
          <AlertDialogCancel disabled={change.isPending}>
            Cancel
          </AlertDialogCancel>
          {/* Not a dialog action: the dialog stays open until Paddle has answered. */}
          <Button
            disabled={!preview.data || change.isPending || change.isError}
            onClick={() => change.mutate()}
          >
            {change.isPending ? "Changing…" : "Confirm change"}
          </Button>
        </AlertDialogFooter>
      </AlertDialogContent>
    </AlertDialog>
  );
}
