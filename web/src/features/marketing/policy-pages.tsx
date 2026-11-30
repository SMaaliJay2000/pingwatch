import { TriangleAlertIcon } from "lucide-react";
import { Alert, AlertDescription, AlertTitle } from "@/components/ui/alert";
import { MarketingLayout } from "./marketing-layout";

type Section = { heading: string; todo: string };

// TODO: replace every placeholder with real, legally reviewed text before going live.
// Paddle also checks these pages before it approves an account.
function PolicyPage({
  title,
  sections,
}: {
  title: string;
  sections: Section[];
}) {
  return (
    <MarketingLayout>
      <article className="mx-auto grid max-w-3xl gap-6">
        <h1 className="text-3xl font-semibold">{title}</h1>
        <Alert>
          <TriangleAlertIcon />
          <AlertTitle>TODO: this page is a placeholder</AlertTitle>
          <AlertDescription>
            It isn't the finished policy and promises nothing yet.
          </AlertDescription>
        </Alert>
        {sections.map((section) => (
          <section key={section.heading} className="grid gap-1">
            <h2 className="text-xl font-semibold">{section.heading}</h2>
            <p className="text-muted-foreground">TODO: {section.todo}</p>
          </section>
        ))}
      </article>
    </MarketingLayout>
  );
}

export function PrivacyPage() {
  return (
    <PolicyPage
      title="Privacy policy"
      sections={[
        {
          heading: "Who we are",
          todo: "the legal name of the business, its address and a contact email.",
        },
        {
          heading: "What we collect",
          todo: "account email, the addresses you monitor, check results, alert channel details, and server logs, which include IP addresses.",
        },
        {
          heading: "Why we use it",
          todo: "the purpose and legal basis for each kind of data.",
        },
        {
          heading: "Who else handles it",
          todo: "the hosting, email, backup and payment providers, and where they keep data.",
        },
        {
          heading: "Cookies",
          todo: "the sign-in cookie, the theme setting kept in the browser, and anything Paddle sets during checkout.",
        },
        {
          heading: "How long we keep it",
          todo: "retention of check history by plan, of logs and of backups, and what deleting an account removes.",
        },
        {
          heading: "Your rights",
          todo: "how to see, correct, export or delete your data, and how to complain.",
        },
      ]}
    />
  );
}

export function TermsPage() {
  return (
    <PolicyPage
      title="Terms of service"
      sections={[
        {
          heading: "The service",
          todo: "what PingWatch does, and that no monitor can promise to catch every outage.",
        },
        {
          heading: "Your account",
          todo: "who may sign up and what you are responsible for.",
        },
        {
          heading: "Acceptable use",
          todo: "monitor only systems you may test; no attacks, scanning or overloading.",
        },
        {
          heading: "Plans and payment",
          todo: "billing periods, renewal, price changes, cancellation, and that Paddle sells the subscription as merchant of record.",
        },
        {
          heading: "Liability",
          todo: "warranty disclaimer and limits of liability.",
        },
        {
          heading: "Ending the service",
          todo: "how either side can end it and what happens to your data.",
        },
        {
          heading: "Law and changes",
          todo: "governing law, and how changes to these terms are announced.",
        },
      ]}
    />
  );
}

export function RefundPage() {
  return (
    <PolicyPage
      title="Refund policy"
      sections={[
        {
          heading: "When you can get a refund",
          todo: "the period and conditions for a refund, consistent with Paddle's buyer terms.",
        },
        {
          heading: "How to ask",
          todo: "the contact address and what to include.",
        },
        {
          heading: "Cancelling",
          todo: "that cancelling stops the next renewal, and how long access lasts afterwards.",
        },
      ]}
    />
  );
}
