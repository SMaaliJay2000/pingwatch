import { TriangleAlertIcon } from "lucide-react";
import type { ReactNode } from "react";
import { Link } from "react-router";
import { Alert, AlertDescription, AlertTitle } from "@/components/ui/alert";
import { historyLength, plans } from "@/features/billing/plans";
import { MarketingLayout } from "./marketing-layout";

// Facts only the owner knows. Anything still in [brackets] is highlighted on the pages.
const business: Record<
  | "legalName"
  | "address"
  | "email"
  | "hosting"
  | "mail"
  | "backups"
  | "effectiveDate",
  string
> = {
  legalName: "[your legal name or registered business name]",
  address: "[your postal address]",
  email: "[your contact email address]",
  hosting: "[hosting company and the country of its servers]",
  mail: "[email delivery company and country]",
  backups: "[backup storage company and country]",
  effectiveDate: "[the date you publish these pages]",
};

// Set to true only after a lawyer has checked the text and every blank is filled in.
// The pages describe how the app works today, so change them when that changes.
const reviewed: boolean = false;

type Section = { heading: string; body: ReactNode };

function Fact({ name }: { name: keyof typeof business }) {
  const value = business[name];

  return value.startsWith("[") ? (
    <mark className="rounded-sm bg-amber-200 px-1 text-amber-950">{value}</mark>
  ) : (
    <>{value}</>
  );
}

function ContactEmail() {
  return business.email.startsWith("[") ? (
    <Fact name="email" />
  ) : (
    <a href={`mailto:${business.email}`}>{business.email}</a>
  );
}

function Outside({ href, children }: { href: string; children: ReactNode }) {
  return (
    <a href={href} target="_blank" rel="noreferrer">
      {children}
    </a>
  );
}

const PaddleBuyerTerms = () => (
  <Outside href="https://www.paddle.com/legal/checkout-buyer-terms">
    Paddle's Buyer Terms
  </Outside>
);

const PaddleRefundPolicy = () => (
  <Outside href="https://www.paddle.com/legal/refund-policy">
    Paddle's Refund Policy
  </Outside>
);

function PolicyPage({
  title,
  intro,
  sections,
}: {
  title: string;
  intro: ReactNode;
  sections: Section[];
}) {
  return (
    <MarketingLayout>
      {/* Narrow on purpose: long text is hard to read across a wide screen. */}
      <article className="mx-auto grid max-w-3xl gap-8 leading-relaxed [&_a]:underline [&_a]:underline-offset-3 [&_li]:pl-1 [&_ul]:grid [&_ul]:list-disc [&_ul]:gap-1.5 [&_ul]:pl-5">
        <header className="grid gap-3">
          <h1 className="text-3xl font-semibold tracking-tight">{title}</h1>
          <p className="text-sm text-muted-foreground">
            In effect from <Fact name="effectiveDate" />
          </p>
          <p>{intro}</p>
        </header>
        {!reviewed && (
          <Alert>
            <TriangleAlertIcon />
            <AlertTitle>Draft: not yet legally reviewed</AlertTitle>
            <AlertDescription>
              This text isn't final and may change before it takes effect.
            </AlertDescription>
          </Alert>
        )}
        {sections.map((section, index) => (
          <section key={section.heading} className="grid gap-3">
            <h2 className="text-xl font-semibold tracking-tight">
              {index + 1}. {section.heading}
            </h2>
            {section.body}
          </section>
        ))}
      </article>
    </MarketingLayout>
  );
}

const privacySections: Section[] = [
  {
    heading: "Who we are",
    body: (
      <p>
        PingWatch is run by <Fact name="legalName" />, of{" "}
        <Fact name="address" />
        . We decide how the personal data described here is used. For anything
        about your data, write to <ContactEmail />.
      </p>
    ),
  },
  {
    heading: "What we keep",
    body: (
      <>
        <ul>
          <li>
            <strong>Your account:</strong> your email address, an account name,
            your time zone if you choose one, and a one-way hash of your
            password. We can't read your password.
          </li>
          <li>
            <strong>What you set up:</strong> monitor names, web addresses,
            hosts, ports, keywords and settings; status pages; and where alerts
            go, such as email addresses, webhook addresses and signing secrets.
          </li>
          <li>
            <strong>What monitoring produces:</strong> the time and result of
            each check, with its status code, response time and any error; daily
            summaries; incidents; and a record of the alerts we sent. A keyword
            check reads a page to look for your words, but we don't save the
            page. When your job calls a heartbeat monitor's address, we record
            the time. We don't read or keep anything the call sends.
          </li>
          <li>
            <strong>Billing:</strong> Paddle takes your payment. We don't
            receive or store your card details. We keep the identifiers Paddle
            gives your customer record and subscription, and the subscription's
            price, state and end date.
          </li>
          <li>
            <strong>Technical data:</strong> we use your IP address for a short
            time, in memory, to limit repeated sign-ins and similar requests.
            Our record of requests holds the method, the path, the result and
            the time taken, but not your IP address or anything after a "?" in
            the address. The secret part of a heartbeat monitor's address is
            hidden in it. Error logs can sometimes include an email address or
            an IP address. Our hosting company may keep its own network records.
          </li>
        </ul>
        <p>
          Don't put passwords or secret keys in a monitor's name or web address.
          We don't encrypt those, and alerts include them.
        </p>
      </>
    ),
  },
  {
    heading: "Why we use it",
    body: (
      <>
        <ul>
          <li>
            <strong>To provide the service you asked for</strong> (our contract
            with you): your account, checks, alerts, status pages and
            subscription.
          </li>
          <li>
            <strong>To keep the service safe and working</strong> (our
            legitimate interest): limiting abuse, finding faults and making
            backups.
          </li>
          <li>
            <strong>To meet legal duties,</strong> where a law requires us to
            keep or share something.
          </li>
        </ul>
        <p>
          We email you to confirm your address, reset your password, tell you
          that your password changed or your account was deleted, and send the
          alerts you set up. We don't sell personal data, show advertising or
          use analytics trackers.
        </p>
      </>
    ),
  },
  {
    heading: "If someone added your email address for alerts",
    body: (
      <p>
        A PingWatch customer can ask us to send alerts to your address. We email
        you to ask first, and send no alerts unless you agree. The request can
        be sent again, up to three times an hour. We keep the address until the
        customer removes it or deletes their account. To have it removed, or to
        stop alerts you agreed to, write to <ContactEmail />.
      </p>
    ),
  },
  {
    heading: "Public status pages",
    body: (
      <p>
        Anyone with the address of a published status page can see its title and
        logo, the names shown for its monitors, whether they are up, 90 days of
        uptime and recent incident times. It doesn't show monitor settings or
        error messages. If its owner doesn't choose a name for a monitor, the
        page shows the monitor's own name, which may be a web address. A logo is
        loaded from the address the owner gave, so the server hosting it
        receives your IP address.
      </p>
    ),
  },
  {
    heading: "Who else handles data",
    body: (
      <>
        <ul>
          <li>
            Hosting: <Fact name="hosting" />
          </li>
          <li>
            Sending email: <Fact name="mail" />
          </li>
          <li>
            Storing encrypted backups: <Fact name="backups" />
          </li>
          <li>
            Payments:{" "}
            <Outside href="https://www.paddle.com/legal/privacy">
              Paddle
            </Outside>
            , which sells our subscriptions and handles your payment details
            under its own privacy notice. We send it a reference to your
            account, so that your payment reaches the right one.
          </li>
          <li>
            Services you connect, such as Slack, Discord, Microsoft Teams or
            your own webhook. Alerts sent there include the monitor's name, the
            address it checks (or, for a heartbeat, how often a call is
            expected), what happened and when, and a link to PingWatch.
          </li>
          <li>
            The sites and servers you monitor receive requests from us. Web
            requests identify themselves as PingWatch.
          </li>
          <li>Authorities, when the law requires it.</li>
        </ul>
        <p>
          These companies may handle data outside your country. Where the law
          asks for safeguards when data crosses a border, we rely on ones it
          accepts.
        </p>
      </>
    ),
  },
  {
    heading: "Cookies and browser storage",
    body: (
      <>
        <ul>
          <li>
            <strong>pw_refresh</strong> keeps you signed in. Scripts on the page
            can't read it. It lasts 14 days from when it was last renewed, and
            is removed when you log out.
          </li>
          <li>
            <strong>sidebar_state</strong> records whether the app's sidebar is
            open. It lasts 7 days.
          </li>
          <li>
            Your light or dark theme choice stays in your browser until you
            clear it.
          </li>
        </ul>
        <p>
          We set no advertising or analytics cookies. Paddle's checkout code
          loads only when you open a checkout or a Paddle payment page, and may
          then set Paddle's own cookies.
        </p>
      </>
    ),
  },
  {
    heading: "How long we keep it",
    body: (
      <>
        <ul>
          <li>
            Detailed check results: {historyLength(plans.free.retentionDays)} on
            Free, {historyLength(plans.starter.retentionDays)} on Starter and{" "}
            {historyLength(plans.pro.retentionDays)} on Pro. Older ones are
            deleted by a nightly cleanup, including after you move to a smaller
            plan.
          </li>
          <li>
            Daily summaries, incidents and records of sent alerts: until you
            delete the monitor or your account. Deleting an alert channel also
            deletes the records of alerts sent to it.
          </li>
          <li>Records of finished alert deliveries: about 90 days.</li>
          <li>
            Sign-in sessions expire after 14 days without use, and expired
            records are then cleared.
          </li>
          <li>
            Application logs: up to 14 daily log files. A second copy kept by
            the server software is limited by size rather than age, so on a
            quiet server it can go back further.
          </li>
          <li>
            Backups: made daily, encrypted, and normally deleted after 14 days.
            If new backups are failing, old ones are kept until one succeeds.
          </li>
          <li>
            An account whose email address is never confirmed stays until you
            ask us to delete it.
          </li>
        </ul>
        <p>
          You can delete your account in Settings. A subscription that would
          renew has to be cancelled first. Deleting removes your account,
          sign-in details, monitors and their history, incidents, alert channels
          and status pages from the live system at once. Copies stay in backups
          and logs until those expire. We keep a list of billing event
          identifiers, types and times, which doesn't include your name or
          email. Paddle keeps its own purchase records, and emails already sent
          remain wherever they were delivered. We may keep what the law requires
          us to.
        </p>
      </>
    ),
  },
  {
    heading: "Your rights",
    body: (
      <>
        <p>
          You can see and change your account name and time zone in Settings,
          and delete your account there. Depending on where you live, you may
          also have the right to get a copy of your data, correct it, have it
          deleted, limit or object to its use, move it elsewhere, or withdraw
          consent. The app has no download button yet. For any of these, write
          to <ContactEmail />. We aim to answer within one month.
        </p>
        <p>
          If you're unhappy with how we handle your data, please tell us. You
          can also complain to the data protection authority where you live. In
          Sri Lanka, that is the Data Protection Authority.
        </p>
      </>
    ),
  },
  {
    heading: "Security",
    body: (
      <p>
        We use HTTPS, store passwords only as hashes, encrypt alert channel
        settings and backups, and keep each account's data apart from other
        accounts'. No system is perfectly secure. If a breach affects your data,
        we'll tell you and the authorities when the law requires it.
      </p>
    ),
  },
  {
    heading: "Children and changes",
    body: (
      <p>
        PingWatch isn't meant for anyone under 18. When this policy changes,
        we'll post the new version here with a new date. We'll email account
        owners about important changes.
      </p>
    ),
  },
];

const termsSections: Section[] = [
  {
    heading: "These terms",
    body: (
      <p>
        PingWatch is run by <Fact name="legalName" />, of{" "}
        <Fact name="address" /> ("we"). By creating an account or using
        PingWatch, you agree to these terms. If you do so for an organisation,
        you confirm that you may agree for it. Our{" "}
        <Link to="/privacy">privacy policy</Link> explains how we handle
        personal data.
      </p>
    ),
  },
  {
    heading: "The service",
    body: (
      <>
        <p>
          PingWatch checks websites, APIs, page keywords, ports and SSL
          certificates at the intervals your plan allows, notices when a
          scheduled job stops calling it, sends the alerts you set up, and hosts
          status pages.
        </p>
        <p>
          <strong>
            No monitor catches every outage or avoids every false alarm.
          </strong>{" "}
          Checks can run late, for example when many monitors use the same host.
          A check shows what our servers could reach, which may differ from what
          your visitors see. Alerts also depend on email providers, chat
          services and networks that we don't control. Don't rely on PingWatch
          as your only safeguard where a failure could cause injury or serious
          loss.
        </p>
      </>
    ),
  },
  {
    heading: "Your account",
    body: (
      <p>
        You must be at least 18. Give an email address you can receive mail at,
        keep your password secret, and tell us quickly if someone else may be
        using your account. You're responsible for what is done through it.
      </p>
    ),
  },
  {
    heading: "Acceptable use",
    body: (
      <>
        <p>
          Monitor only systems that you own or have permission to monitor, for
          example your clients' sites. You must not:
        </p>
        <ul>
          <li>
            use PingWatch to attack, flood, load-test or scan any system or
            network;
          </li>
          <li>
            try to reach private or internal networks, or get around our safety
            checks or limits, including by opening extra accounts to avoid plan
            limits;
          </li>
          <li>send alerts or messages to people who haven't agreed to them;</li>
          <li>
            publish a status page that is unlawful, misleading or pretends to be
            someone else, or infringes anyone's rights;
          </li>
          <li>disrupt the service or try to access other people's data.</li>
        </ul>
        <p>
          We may limit, suspend or close an account that breaks these rules,
          puts the service or others at risk, or when the law requires it. Where
          we reasonably can, we'll tell you first and explain why.
        </p>
      </>
    ),
  },
  {
    heading: "Plans and payment",
    body: (
      <>
        <p>
          There's a Free plan and paid plans, with limits and prices in US
          dollars shown on our <Link to="/">home page</Link>. Taxes may be added
          at checkout.
        </p>
        <p>
          Our order process is conducted by our online reseller Paddle.com,
          which is the Merchant of Record for our orders. Paddle handles billing
          questions and refunds, and <PaddleBuyerTerms /> apply to your
          purchase. For help with PingWatch itself, contact us.
        </p>
        <ul>
          <li>
            Paid plans are billed monthly or yearly and{" "}
            <strong>renew automatically</strong> until cancelled.
          </li>
          <li>
            You can cancel at any time from Billing, under Manage subscription,
            or through Paddle. You keep your plan until the end of the period
            you paid for.
          </li>
          <li>
            When you change plans, you're shown any charge or credit before you
            confirm.
          </li>
          <li>
            If a payment fails, you keep your plan while payment is retried. If
            the subscription is then paused or cancelled, the Free limits apply.
          </li>
          <li>
            When you move to a smaller plan, monitors over its limit are paused,
            newest first; check history older than it allows is deleted; and
            alert types it lacks stop working. A monitor that would then alert
            nobody emails you instead.
          </li>
          <li>
            We'll give at least 30 days' notice of a price increase. It applies
            from a later renewal, and you can cancel before then.
          </li>
          <li>
            Refunds are covered by our <Link to="/refunds">refund policy</Link>.
          </li>
        </ul>
      </>
    ),
  },
  {
    heading: "Your content",
    body: (
      <p>
        What you put into PingWatch stays yours. You allow us to store, process
        and, on published status pages and in alerts, show or send it as needed
        to run the service. You confirm that you have the right to give it to
        us.
      </p>
    ),
  },
  {
    heading: "Changes to the service",
    body: (
      <p>
        We work to keep PingWatch available, but we don't promise a level of
        uptime, and it will sometimes be unavailable. We may change features,
        including the Free plan. If we remove a major paid feature or close the
        service, we'll give at least 30 days' notice where we can. If we close
        the service, we'll refund the unused part of anything paid in advance.
      </p>
    ),
  },
  {
    heading: "Ending the agreement",
    body: (
      <p>
        You can delete your account in Settings at any time, after cancelling
        any subscription that would renew. We may end the agreement for a
        serious or repeated breach of these terms. If we end it when you haven't
        broken them, we'll refund the unused part of anything paid in advance.
        Terms about liability and law continue to apply afterwards.
      </p>
    ),
  },
  {
    heading: "Disclaimer and liability",
    body: (
      <>
        <p>
          As far as the law allows, PingWatch is provided "as is" and "as
          available", without any other promise or warranty, including that it
          will be uninterrupted, free of errors or fit for a particular purpose.
        </p>
        <p>
          As far as the law allows, we aren't liable for lost profit, revenue,
          business, reputation or data, or for indirect loss, including loss
          caused by a missed, late or false alert or by the downtime of anything
          you monitor. Our total liability for all claims is limited to the
          greater of what you paid for PingWatch in the 12 months before the
          event, or 50 US dollars.
        </p>
        <p>
          Nothing in these terms limits liability that can't legally be limited,
          such as for fraud, or takes away rights you have as a consumer.
        </p>
      </>
    ),
  },
  {
    heading: "Law and disputes",
    body: (
      <p>
        The laws of Sri Lanka govern these terms, and the courts of Sri Lanka
        deal with disputes about them. If you're a consumer, you keep the
        protections that the law where you live doesn't let you give up, and you
        may be able to bring a claim in your local courts. Please contact us
        first, so we can try to put things right.
      </p>
    ),
  },
  {
    heading: "Changes and contact",
    body: (
      <p>
        We may update these terms. We'll post the new version here, and email
        account owners at least 30 days before an important change takes effect,
        unless the law or security requires it sooner. If you don't accept it,
        cancel and delete your account before then. Questions go to{" "}
        <ContactEmail />.
      </p>
    ),
  },
];

const refundSections: Section[] = [
  {
    heading: "14-day money-back guarantee",
    body: (
      <p>
        If you're not happy with a paid plan, ask within{" "}
        <strong>14 days of your first payment</strong> for PingWatch and we'll
        refund that payment in full, whether you chose monthly or yearly
        billing. You don't need to give a reason.
      </p>
    ),
  },
  {
    heading: "Later payments",
    body: (
      <>
        <p>
          The guarantee doesn't cover renewals, charges for changing plans or
          any other later payment. Those aren't normally refunded, though Paddle
          may decide to refund one.
        </p>
        <p>
          This doesn't limit rights the law gives you. For example, consumers in
          some countries have a right to withdraw within a set period, and
          rights if a service isn't as described or is faulty.{" "}
          <PaddleRefundPolicy /> explains more. Where it, this policy and your
          legal rights differ, you get whichever protects you most.
        </p>
      </>
    ),
  },
  {
    heading: "How to ask",
    body: (
      <>
        <ul>
          <li>Use the support link in your Paddle receipt;</li>
          <li>
            go to <Outside href="https://paddle.net">paddle.net</Outside> and
            choose the option to request a refund; or
          </li>
          <li>
            write to <ContactEmail />, and we'll arrange it with Paddle.
          </li>
        </ul>
        <p>
          Tell us the email address you used at checkout and, if you have it,
          the receipt number. Never send card details. Refunds are paid through
          Paddle, normally to the way you paid. When the money reaches you
          depends on your bank or card company.
        </p>
      </>
    ),
  },
  {
    heading: "After a refund",
    body: (
      <p>
        We end the subscription, so it doesn't charge you again, and your
        account moves to the Free plan with its limits. Refunds may be refused
        where there is fraud or abuse, unless the law says otherwise.
      </p>
    ),
  },
  {
    heading: "Cancelling",
    body: (
      <p>
        To stop future charges, cancel from Billing, under Manage subscription,
        or through Paddle. Cancelling stops the next renewal; your plan lasts
        until the end of the period you paid for. Cancelling by itself doesn't
        refund anything. Deleting your account isn't a refund request either,
        and a subscription that would renew must be cancelled before you can
        delete it.
      </p>
    ),
  },
];

export function PrivacyPage() {
  return (
    <PolicyPage
      title="Privacy policy"
      intro="What PingWatch keeps about you, why, who else sees it and what you can do about it."
      sections={privacySections}
    />
  );
}

export function TermsPage() {
  return (
    <PolicyPage
      title="Terms of service"
      intro="The agreement between you and PingWatch."
      sections={termsSections}
    />
  );
}

export function RefundPage() {
  return (
    <PolicyPage
      title="Refund policy"
      intro="When you can get your money back, and how to ask."
      sections={refundSections}
    />
  );
}
