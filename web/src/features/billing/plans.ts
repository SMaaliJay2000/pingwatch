import { formatInterval } from "@/lib/format";
import type { BillingInterval, PlanTier } from "@/lib/types";

// For display only: the API enforces the limits and Paddle charges the prices, so a change
// to either must be made here too. Only features that are built are listed.
export const plans = {
  free: {
    name: "Free",
    price: { monthly: 0, yearly: 0 },
    monitors: 5,
    minIntervalSec: 300,
    retentionDays: 7,
    statusPages: 1,
    alerts: "Email and Telegram alerts",
    rank: 0,
  },
  starter: {
    name: "Starter",
    price: { monthly: 9, yearly: 90 },
    monitors: 25,
    minIntervalSec: 60,
    retentionDays: 90,
    statusPages: 3,
    alerts: "Email, Telegram, webhook, Slack and Discord alerts",
    rank: 1,
  },
  pro: {
    name: "Pro",
    price: { monthly: 29, yearly: 290 },
    monitors: 100,
    minIntervalSec: 30,
    retentionDays: 365,
    statusPages: 10,
    alerts: "Email, Telegram, webhook, Slack, Discord and Microsoft Teams alerts",
    rank: 2,
  },
} satisfies Record<PlanTier, unknown>;

export const planTiers = Object.keys(plans) as PlanTier[];

export const periodNames: Record<BillingInterval, string> = {
  monthly: "month",
  yearly: "year",
};

export const historyLength = (days: number) =>
  days === 365 ? "1 year" : `${days} days`;

export const checkFrequency = (seconds: number) =>
  formatInterval(seconds).toLowerCase();

export function planFeatures(tier: PlanTier) {
  const plan = plans[tier];

  return [
    `${plan.monitors} monitors`,
    `Checks as often as ${checkFrequency(plan.minIntervalSec)}`,
    `${historyLength(plan.retentionDays)} of check history`,
    `${plan.statusPages} status ${plan.statusPages === 1 ? "page" : "pages"}`,
    plan.alerts,
  ];
}

/** An amount in the currency's smallest unit, such as cents. */
export function formatMoney(amount: number, currency: string) {
  const format = new Intl.NumberFormat(undefined, {
    style: "currency",
    currency,
  });
  const digits = format.resolvedOptions().maximumFractionDigits ?? 2;

  return format.format(amount / 10 ** digits);
}
