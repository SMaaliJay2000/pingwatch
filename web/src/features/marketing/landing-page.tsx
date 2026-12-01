import { ActivityIcon, BellRingIcon, CheckIcon, GlobeIcon } from "lucide-react";
import { Link, useLocation } from "react-router";
import { Alert, AlertTitle } from "@/components/ui/alert";
import { Button } from "@/components/ui/button";
import {
  Card,
  CardContent,
  CardDescription,
  CardFooter,
  CardHeader,
  CardTitle,
} from "@/components/ui/card";
import { planFeatures, plans, planTiers } from "@/features/billing/plans";
import { MarketingLayout } from "./marketing-layout";

// Only what is built.
const features = [
  {
    icon: ActivityIcon,
    title: "Checks that confirm before they alert",
    text: "Watch websites, APIs, keywords, ports and SSL certificates. A failed check is tried again before anyone is told, so one blip doesn't wake you.",
  },
  {
    icon: BellRingIcon,
    title: "Alerts where you'll see them",
    text: "Hear when something goes down, get reminders while it stays down, and hear when it recovers. By email, on paid plans by webhook, Slack or Discord, and on Pro by Microsoft Teams.",
  },
  {
    icon: GlobeIcon,
    title: "Public status pages",
    text: "Share a page that shows your visitors what is working and what isn't, without giving them an account.",
  },
];

export function LandingPage() {
  // Set by the Settings page, which sends people here after deleting their account.
  const state = useLocation().state as { accountDeleted?: boolean } | null;

  return (
    <MarketingLayout>
      <meta
        name="description"
        content="PingWatch checks your websites, APIs and ports, alerts you when they go down, and hosts public status pages."
      />

      <div className="mx-auto grid max-w-6xl gap-16">
        {state?.accountDeleted && (
          <Alert role="status">
            <CheckIcon />
            <AlertTitle>Your account has been deleted.</AlertTitle>
          </Alert>
        )}
        <section className="grid justify-items-center gap-5 text-center">
          <h1 className="max-w-3xl text-4xl font-semibold tracking-tight text-balance sm:text-5xl">
            Know your site is down before your customers tell you
          </h1>
          <p className="max-w-2xl text-lg text-pretty text-muted-foreground">
            PingWatch checks your websites, APIs and ports around the clock,
            alerts you when something breaks, and keeps your users informed with
            a status page.
          </p>
          <Button asChild size="lg">
            <Link to="/signup">Start monitoring for free</Link>
          </Button>
        </section>

        <section aria-label="Features" className="grid gap-8 md:grid-cols-3">
          {features.map(({ icon: Icon, title, text }) => (
            <div key={title} className="grid content-start gap-2">
              <Icon aria-hidden className="size-6" />
              <h2 className="text-lg font-semibold">{title}</h2>
              <p className="text-muted-foreground">{text}</p>
            </div>
          ))}
        </section>

        <section aria-labelledby="pricing" className="grid gap-6">
          <div className="grid gap-1 text-center">
            <h2 id="pricing" className="text-2xl font-semibold">
              Pricing
            </h2>
            <p className="text-muted-foreground">
              Prices are in US dollars. Any tax is shown at checkout.
            </p>
          </div>

          <ul className="grid gap-4 md:grid-cols-3">
            {planTiers.map((tier) => {
              const plan = plans[tier];

              return (
                <li key={tier} className="grid">
                  <Card>
                    <CardHeader>
                      <CardTitle>
                        <h3>{plan.name}</h3>
                      </CardTitle>
                      <p>
                        <span className="text-3xl font-semibold">
                          ${plan.price.monthly}
                        </span>
                        <span className="text-muted-foreground"> a month</span>
                      </p>
                      <CardDescription>
                        {plan.price.yearly > 0
                          ? `or $${plan.price.yearly} a year`
                          : "No card needed"}
                      </CardDescription>
                    </CardHeader>
                    <CardContent className="flex-1">
                      <ul className="grid gap-2 text-sm">
                        {planFeatures(tier).map((feature) => (
                          <li key={feature} className="flex gap-2">
                            <CheckIcon
                              aria-hidden
                              className="mt-0.5 size-4 shrink-0"
                            />
                            {feature}
                          </li>
                        ))}
                      </ul>
                    </CardContent>
                    <CardFooter>
                      {/* Everyone starts free; paid plans are chosen on the billing page. */}
                      <Button
                        asChild
                        className="w-full"
                        variant={tier === "free" ? "default" : "outline"}
                      >
                        <Link
                          to="/signup"
                          aria-label={`Sign up, then choose ${plan.name}`}
                        >
                          {tier === "free"
                            ? "Sign up free"
                            : "Sign up, then upgrade"}
                        </Link>
                      </Button>
                    </CardFooter>
                  </Card>
                </li>
              );
            })}
          </ul>
        </section>
      </div>
    </MarketingLayout>
  );
}
