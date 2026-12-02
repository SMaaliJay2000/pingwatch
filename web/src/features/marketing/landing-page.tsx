import {
  ActivityIcon,
  ArrowRightIcon,
  BellRingIcon,
  CheckIcon,
  GlobeIcon,
} from "lucide-react";
import { Link, useLocation } from "react-router";
import { Backdrop } from "@/components/backdrop";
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
import { ExampleStatus } from "./example-status";
import { MarketingLayout } from "./marketing-layout";

// Only what is built.
const features = [
  {
    icon: ActivityIcon,
    title: "Checks that confirm before they alert",
    text: "Watch websites, APIs, keywords, ports and SSL certificates, and hear when a cron job stops calling in. A failure is looked at twice before anyone is told, so one blip doesn't wake you.",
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

      <Backdrop />
      <div className="mx-auto grid max-w-6xl gap-20 sm:gap-28">
        {state?.accountDeleted && (
          <Alert role="status">
            <CheckIcon />
            <AlertTitle>Your account has been deleted.</AlertTitle>
          </Alert>
        )}
        {/* Seen once per visit, so it may slide in. It doesn't fade, so it's never invisible. */}
        <section className="grid justify-items-center gap-6 text-center motion-safe:animate-in motion-safe:duration-500 motion-safe:ease-out motion-safe:slide-in-from-bottom-3">
          <p className="flex items-center gap-2 rounded-full border bg-card px-3 py-1 text-sm text-muted-foreground shadow-xs">
            <span
              aria-hidden="true"
              className="size-2 rounded-full bg-[#0ca30c]"
            />
            Uptime monitoring and status pages
          </p>
          <h1 className="max-w-5xl text-4xl font-semibold tracking-tight text-balance sm:text-5xl sm:leading-[1.12] lg:text-6xl lg:leading-[1.1]">
            Know your site is down{" "}
            <span className="text-primary sm:block dark:text-indigo-300">
              before your customers tell you
            </span>
          </h1>
          <p className="max-w-2xl text-lg text-pretty text-muted-foreground">
            PingWatch checks your websites, APIs and ports around the clock,
            alerts you when something breaks, and keeps your users informed with
            a status page.
          </p>
          <div className="flex flex-wrap justify-center gap-3">
            <Button asChild size="lg">
              <Link to="/signup">
                Start monitoring for free
                <ArrowRightIcon data-icon="inline-end" />
              </Link>
            </Button>
            <Button asChild size="lg" variant="outline">
              <a href="#plans">See pricing</a>
            </Button>
          </div>
          <ExampleStatus />
        </section>

        <section aria-label="Features" className="grid gap-4 md:grid-cols-3">
          {features.map(({ icon: Icon, title, text }) => (
            <Card key={title}>
              <CardContent className="grid content-start gap-3">
                <span className="flex size-11 items-center justify-center rounded-xl bg-primary/10 text-primary dark:bg-primary/25 dark:text-indigo-200">
                  <Icon aria-hidden="true" className="size-5" />
                </span>
                <h2 className="text-lg font-semibold">{title}</h2>
                <p className="leading-relaxed text-muted-foreground">{text}</p>
              </CardContent>
            </Card>
          ))}
        </section>

        <section
          aria-labelledby="pricing"
          id="plans"
          className="grid scroll-mt-20 gap-8"
        >
          <div className="grid gap-2 text-center">
            <h2 id="pricing" className="text-3xl font-semibold tracking-tight">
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
                  <Card
                    className={
                      tier === "starter" ? "shadow-lg ring-2 ring-primary" : ""
                    }
                  >
                    <CardHeader>
                      <CardTitle>
                        <h3>{plan.name}</h3>
                      </CardTitle>
                      <p>
                        <span className="text-4xl font-semibold tracking-tight">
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
                              className="mt-0.5 size-4 shrink-0 text-primary dark:text-indigo-300"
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
                        variant={tier === "starter" ? "default" : "outline"}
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

        <section className="grid justify-items-center gap-4 rounded-2xl bg-primary px-6 py-12 text-center text-primary-foreground shadow-lg">
          <h2 className="text-2xl font-semibold tracking-tight sm:text-3xl">
            Add your first monitor
          </h2>
          <p className="max-w-xl text-pretty">
            Start on the Free plan with {plans.free.monitors} monitors. No card
            needed.
          </p>
          <Button
            asChild
            size="lg"
            className="bg-white text-indigo-700 hover:bg-white/90"
          >
            <Link to="/signup">Create your account</Link>
          </Button>
        </section>
      </div>
    </MarketingLayout>
  );
}
