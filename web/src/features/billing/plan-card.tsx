import { CheckIcon } from "lucide-react";
import type { ReactNode } from "react";
import { Badge } from "@/components/ui/badge";
import { Card, CardContent, CardHeader, CardTitle } from "@/components/ui/card";
import type { BillingInterval, PlanTier } from "@/lib/types";
import { periodNames, planFeatures, plans } from "./plans";

type Props = {
  tier: PlanTier;
  interval: BillingInterval;
  current: boolean;
  children?: ReactNode;
};

export function PlanCard({ tier, interval, current, children }: Props) {
  const plan = plans[tier];

  return (
    <Card className={current ? "ring-2 ring-primary" : undefined}>
      <CardHeader>
        <CardTitle className="flex items-center justify-between gap-2">
          <h3 className="text-lg">{plan.name}</h3>
          {current && <Badge>Current plan</Badge>}
        </CardTitle>
        <p>
          <span className="text-4xl font-semibold tracking-tight">
            ${plan.price[interval]}
          </span>
          {tier !== "free" && (
            <span className="text-muted-foreground">
              {" "}
              per {periodNames[interval]}
            </span>
          )}
        </p>
      </CardHeader>
      <CardContent className="flex grow flex-col justify-between gap-4">
        <ul className="grid gap-2 text-sm">
          {planFeatures(tier).map((feature) => (
            <li key={feature} className="flex gap-2">
              <CheckIcon
                aria-hidden="true"
                className="mt-0.5 size-4 shrink-0 text-primary dark:text-indigo-300"
              />
              {feature}
            </li>
          ))}
        </ul>
        {children}
      </CardContent>
    </Card>
  );
}
