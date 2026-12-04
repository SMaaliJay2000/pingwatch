import {
  BellRingIcon,
  CircleHelpIcon,
  CreditCardIcon,
  GlobeIcon,
  HeartPulseIcon,
  LayoutDashboardIcon,
  PlugIcon,
  RocketIcon,
  SettingsIcon,
  ShieldCheckIcon,
  TextSearchIcon,
  TriangleAlertIcon,
  WorkflowIcon,
  type LucideIcon,
} from "lucide-react";
import { checkFrequency, historyLength, plans } from "@/features/billing/plans";

// The user manual. Plain data, so it can be searched. In the text, `back-ticks` mark something
// to type or click; every other character is shown as written.
//
// When a feature changes, change its topic here in the same commit.

export type Block =
  | { kind: "heading"; text: string }
  | { kind: "text"; text: string }
  | { kind: "steps"; title?: string; items: string[] }
  | { kind: "list"; title?: string; items: string[] }
  | { kind: "code"; title: string; text: string }
  | { kind: "note"; title: string; text: string }
  | { kind: "table"; head: string[]; rows: string[][] }
  | { kind: "faq"; items: { q: string; a: string }[] };

export type Topic = {
  id: string;
  title: string;
  icon: LucideIcon;
  summary: string;
  blocks: Block[];
  /** Pages in the app this topic is about. */
  open?: { to: string; label: string }[];
};

const planRows = (row: (plan: (typeof plans)[keyof typeof plans]) => string[]) =>
  Object.values(plans).map(row);

export const topics: Topic[] = [
  {
    id: "getting-started",
    title: "Getting started",
    icon: RocketIcon,
    summary: "Create an account and watch your first website in a minute.",
    open: [{ to: "/app", label: "Open the dashboard" }],
    blocks: [
      {
        kind: "steps",
        items: [
          "Sign up with your email address and a password of at least 10 characters.",
          "Open the email we send you and click the link to confirm your address.",
          "On the dashboard, type your website's address, such as `example.com`, and press the button. PingWatch starts checking it straight away.",
          "If the site stops answering, we email you at your account address. You don't have to set anything else up for that.",
        ],
      },
      {
        kind: "text",
        text: "After that, you can add other kinds of monitor (a page's text, a port, a certificate, a scheduled job), send alerts to Slack or other places, and publish a status page for your customers. Each has its own topic in this manual.",
      },
      {
        kind: "list",
        title: "Where things are",
        items: [
          "`Dashboard`: all your monitors, with their status and uptime. Click one for its history.",
          "`Incidents`: every outage, how long it lasted and why.",
          "`Channels`: where alerts are sent.",
          "`Status pages`: public pages you can share.",
          "`Billing` and `Settings`: your plan, time zone and password.",
        ],
      },
    ],
  },
  {
    id: "website",
    title: "Watch a website or API",
    icon: GlobeIcon,
    summary: "Get told when a web address stops answering properly.",
    open: [{ to: "/app/monitors/new", label: "Create a monitor" }],
    blocks: [
      {
        kind: "text",
        text: "An HTTP monitor requests a web address on a schedule. It is up when the answer arrives in time with an accepted status code.",
      },
      {
        kind: "steps",
        items: [
          "On the dashboard choose `New monitor`, then the type `Website or API (HTTP)`.",
          "Give it a name and enter the full address, starting with `https://` or `http://`.",
          "Leave the other settings alone unless you need them. They are explained below.",
          "Choose how often to check and which channels should hear about problems, then save.",
        ],
      },
      {
        kind: "table",
        head: ["Setting", "What it does"],
        rows: [
          ["Method", "GET is right for most pages. HEAD is lighter, but some servers answer it differently. POST is for endpoints that expect it."],
          ["Expected status", 'Which status codes count as up. The default is "200-399". Write ranges and lists like "200-299" or "200,301".'],
          ["Timeout", "How long to wait for an answer, from 1 to 30 seconds. Slower than that counts as a failure. The default is 10."],
          ["Check how often", `How long between checks. Your plan sets the shortest: Free ${checkFrequency(plans.free.minIntervalSec)}, Starter ${checkFrequency(plans.starter.minIntervalSec)}, Pro ${checkFrequency(plans.pro.minIntervalSec)}.`],
        ],
      },
      {
        kind: "note",
        title: "Good to know",
        text: "Redirects are followed, up to 5. We only check addresses on the public internet, so `localhost` and private network addresses can't be monitored this way. For those, use a heartbeat monitor.",
      },
    ],
  },
  {
    id: "keyword",
    title: "Check for text on a page",
    icon: TextSearchIcon,
    summary: "Catch pages that load but show the wrong thing.",
    open: [{ to: "/app/monitors/new", label: "Create a monitor" }],
    blocks: [
      {
        kind: "text",
        text: "A site can answer with a normal status and still be broken, for example an error message inside a page that loads fine. A keyword monitor reads the page and looks for your words.",
      },
      {
        kind: "steps",
        items: [
          "Choose `New monitor` and pick `Keyword on a page`.",
          "Enter the address of the page.",
          "Choose `contains` to be up while the text is there, or `does not contain` to be up while it is absent, for example a word like `Error`.",
          "Enter the text. Letter case matters: `Sale` and `sale` are different.",
        ],
      },
      {
        kind: "note",
        title: "Good to know",
        text: "We read the first 1 MB of the page, so text that appears only far down a very large page isn't seen. We don't save the page.",
      },
    ],
  },
  {
    id: "port",
    title: "Watch a port (TCP)",
    icon: PlugIcon,
    summary: "Check that a database, mail server or game server accepts connections.",
    open: [{ to: "/app/monitors/new", label: "Create a monitor" }],
    blocks: [
      {
        kind: "text",
        text: "A TCP monitor tries to open a connection to a host and port. It is up when the connection opens. It sends no data.",
      },
      {
        kind: "steps",
        items: [
          "Choose `New monitor` and pick `TCP port`.",
          "Enter the host, such as `db.example.com`, and the port number, such as `5432`.",
          "Save. The default timeout is 5 seconds.",
        ],
      },
      {
        kind: "note",
        title: "Good to know",
        text: "The host must be reachable from the internet. If your firewall only lets certain addresses in, a port that works for you can look closed to us.",
      },
    ],
  },
  {
    id: "ssl",
    title: "Watch an SSL certificate",
    icon: ShieldCheckIcon,
    summary: "Be warned before a certificate expires.",
    open: [{ to: "/app/monitors/new", label: "Create a monitor" }],
    blocks: [
      {
        kind: "text",
        text: "An expired certificate makes browsers show a scary warning and can take a site offline for visitors. An SSL monitor checks the certificate once a day by default.",
      },
      {
        kind: "steps",
        items: [
          "Choose `New monitor` and pick `SSL certificate`.",
          "Enter the host, such as `example.com`. The port is 443 if you leave it empty.",
          "Save.",
        ],
      },
      {
        kind: "list",
        title: "What you get",
        items: [
          "A down alert if the certificate is invalid, doesn't match the host or has expired.",
          "A warning 30, 14, 7 and 1 days before it expires. Each warning is sent once.",
        ],
      },
    ],
  },
  {
    id: "heartbeat",
    title: "Watch a scheduled job (heartbeat)",
    icon: HeartPulseIcon,
    summary: "Find out when a backup, report or cron job stops running.",
    open: [{ to: "/app/monitors/new", label: "Create a monitor" }],
    blocks: [
      { kind: "heading", text: "What it is" },
      {
        kind: "text",
        text: "Most monitors work by PingWatch calling your website. A scheduled job, such as a nightly backup, has nothing for us to call, and when it breaks it usually fails silently. A heartbeat monitor turns this around: your job calls PingWatch each time it succeeds. If a call doesn't arrive in time, we alert you.",
      },
      {
        kind: "text",
        text: "The monitor gets a private address. After each successful run, your job requests it. Each call restarts a countdown. If the countdown runs out, the job is late and you are alerted.",
      },

      { kind: "heading", text: "Set it up in PingWatch" },
      {
        kind: "steps",
        items: [
          "Choose `New monitor` and pick `Cron job (heartbeat)`.",
          "Give it a name, such as `Nightly backup`.",
          "Choose how the job is timed. `At set times` is for a job that runs at a clock time, such as every night at 11:30 PM. `Every so often` is for a job that simply repeats, such as every 15 minutes.",
          "For `At set times`, enter the time the job runs (add up to four), tick the days it runs on, and choose the time zone of the server the job runs on. For `Every so often`, set `The job runs` to how often it runs.",
          "Set `Grace time` to the job's run time plus some slack. A backup that takes 10 minutes needs about 30 minutes. Too short causes false alarms; too long delays the alert.",
          "Choose which channels should be told, then save.",
          "On the monitor's page, copy the `Ping address`. It looks like `https://your-pingwatch-address/hb/…` followed by a long secret.",
        ],
      },
      {
        kind: "note",
        title: "Pending is normal at first",
        text: "A monitor that runs every so often shows Pending until the first call arrives. It counts nothing as late and sends no alerts until then. A monitor at set times is different: it is waited for from the first set time after you create it, so if the job doesn't call by then (plus the grace time), you are alerted even before the first call. Each monitor becomes Up when your job calls the address.",
      },

      { kind: "heading", text: "On a Windows server" },
      {
        kind: "text",
        text: "This example runs a job every night at 11:30 PM with Task Scheduler. It tells PingWatch only when the job succeeded. In PingWatch, choose `At set times`, enter `11:30 PM`, keep `Every day`, choose the time zone of the Windows server, and give it a grace time such as 30 minutes.",
      },
      {
        kind: "steps",
        title: "1. Write a small script",
        items: [
          "Create a file such as `C:\\Jobs\\nightly-job.ps1`. Replace the first command with your own job, and paste your ping address.",
        ],
      },
      {
        kind: "code",
        title: "C:\\Jobs\\nightly-job.ps1",
        text: `& "C:\\Jobs\\backup.exe"

if ($LASTEXITCODE -eq 0) {
    curl.exe -fsS -m 10 --retry 3 -o NUL "PASTE-YOUR-PING-ADDRESS-HERE"
}`,
      },
      {
        kind: "text",
        text: "`curl.exe` comes with Windows 10, Windows 11 and Windows Server 2019 or newer. On an older system, use this line instead of the `curl.exe` one:",
      },
      {
        kind: "code",
        title: "Without curl.exe",
        text: `Invoke-WebRequest -Uri "PASTE-YOUR-PING-ADDRESS-HERE" -UseBasicParsing -TimeoutSec 10 | Out-Null`,
      },
      {
        kind: "steps",
        title: "2. Schedule it",
        items: [
          "Open `Task Scheduler` and choose `Create Task…` (not Create Basic Task).",
          "On `General`, name the task and choose `Run whether user is logged on or not`.",
          "On `Triggers`, choose `New…`, then `Daily`, and set the start time to `11:30:00 PM`.",
          "On `Actions`, choose `New…` and `Start a program`. Set `Program/script` to `powershell.exe` and `Add arguments` to `-NoProfile -ExecutionPolicy Bypass -File \"C:\\Jobs\\nightly-job.ps1\"`.",
          "On `Settings`, tick `Run task as soon as possible after a scheduled start is missed`, so a server that was off at 11:30 PM runs the job when it is back.",
          "Choose `OK` and enter the Windows password if asked.",
        ],
      },
      {
        kind: "steps",
        title: "3. Test it",
        items: [
          "In Task Scheduler, right-click the task and choose `Run`.",
          "In PingWatch, open the monitor. A `Received` call appears under `Recent calls` and the status becomes Up.",
        ],
      },
      {
        kind: "text",
        text: "The server only needs to make outbound web requests. Nothing has to be opened to the internet.",
      },

      { kind: "heading", text: "On Linux or macOS" },
      {
        kind: "text",
        text: "Add the call after your command with `&&`, so it runs only if the command succeeded. This crontab line runs a backup at 2 a.m.:",
      },
      {
        kind: "code",
        title: "crontab",
        text: "0 2 * * * /usr/local/bin/backup.sh && curl -fsS -m 10 --retry 3 -o /dev/null PASTE-YOUR-PING-ADDRESS-HERE",
      },
      {
        kind: "text",
        text: "Any tool that can make a web request works, in any language. A GET or POST is accepted and the body is ignored.",
      },

      { kind: "heading", text: "How lateness is decided" },
      {
        kind: "text",
        text: "At set times: the call is due by the next set time plus the grace time. With 11:30 PM and 30 minutes of grace, a call that arrives by midnight is on time, even on a night when the job runs slowly. After each call, we look to the next set time on your days. A call that arrives up to a minute before a set time still counts for the earlier one.",
      },
      {
        kind: "text",
        text: "Every so often: after each call, the next one is expected one period plus the grace time later. With `Daily` and 30 minutes of grace, a job that normally finishes around 11:40 PM is fine even on a night when it finishes at 11:55 PM.",
      },
      {
        kind: "note",
        title: "Clock changes",
        text: "If your time zone changes its clocks, a set time that the clocks skip counts as the moment they resume, and a set time that happens twice counts as the first one. A job on UTC is never affected.",
      },
      {
        kind: "text",
        text: "If no call arrives in time, we look once more after about 20 seconds. Then the monitor goes Down, an incident opens and alerts are sent. The next call closes the incident and sends a recovery alert.",
      },

      { kind: "heading", text: "Keeping it safe" },
      {
        kind: "list",
        items: [
          "The address is a secret. Anyone who has it can tell PingWatch your job ran, so don't put it in public code or share it.",
          "If it leaks, open the monitor and choose `New address`. The old one stops working at once, so update your job to use the new one.",
          "Opening the address in a browser counts as a call.",
          "Call it once per run. An address accepts up to 10 calls a minute.",
          "While a monitor is paused, calls are ignored.",
          "A heartbeat monitor counts toward your plan's monitor limit. It can't be changed into another type, or the other way round. Create a new one instead.",
        ],
      },
    ],
  },
  {
    id: "alerts",
    title: "Alert channels",
    icon: BellRingIcon,
    summary: "Choose where alerts go: email, Telegram, Slack, Discord, Teams or your own server.",
    open: [{ to: "/app/channels", label: "Open Channels" }],
    blocks: [
      {
        kind: "text",
        text: "A channel is a place alerts are sent. You can have several, and each monitor can use any of them. New monitors use all your channels unless you choose otherwise. When you create your first monitor, your account email is added as a channel for you, so it is never silent.",
      },
      {
        kind: "table",
        head: ["Plan", "Channels"],
        rows: planRows((plan) => [plan.name, plan.alerts]),
      },
      {
        kind: "steps",
        title: "Add a channel",
        items: [
          "Open `Channels` and choose a type under `Add a channel`.",
          "Fill in the address or URL (see below for each type).",
          "Choose `Send test`. A sample alert arrives, and nothing is saved yet. This is the best way to check you got it right.",
          "Choose `Add channel`.",
          "A new channel is used by new monitors. To use it on a monitor you already have, edit that monitor and tick the channel.",
        ],
      },
      { kind: "heading", text: "Email" },
      {
        kind: "text",
        text: "Enter the address. If it isn't yours, we send a message to it first, and alerts start only after that person confirms. Until then the channel shows `Not confirmed yet`.",
      },
      { kind: "heading", text: "Telegram" },
      {
        kind: "text",
        text: "Telegram needs no address or URL. We have one PingWatch bot, and you link it to the chat you want, which can be you alone or a group. The steps differ a little from the other types:",
      },
      {
        kind: "steps",
        title: "Connect Telegram",
        items: [
          "Under `Add a channel`, choose `Telegram` and then `Add channel`. If you don't see Telegram, it isn't set up on this server yet.",
          "On the new channel, choose `Connect to Telegram`.",
          "Choose `Open Telegram`, or `Add to a group` for a group. Telegram opens with the PingWatch bot.",
          "Press `Start` in Telegram (in a group, choose the group and then press `Start`). The bot replies `Connected`.",
          "Back in PingWatch, the channel changes to the chat's name within a few seconds. Choose `Send test` on the channel to check it.",
        ],
      },
      {
        kind: "list",
        title: "Good to know",
        items: [
          "The link is good for 15 minutes and works once. Choose `Connect to Telegram` again for a new one.",
          "To send alerts to a different chat, choose `Connect a different chat`. The old chat stays connected until the new one is.",
          "Until a chat is connected, the channel shows `Not connected` and gets no alerts.",
          "Alerts arrive as plain messages. Anyone in a group can read them, so use a group only for people who should see your monitors' names.",
          "If you remove the bot from a group, or block it, alerts to that chat fail. Connect the channel again.",
        ],
      },
      { kind: "heading", text: "Slack" },
      {
        kind: "text",
        text: "In Slack, create an incoming webhook for the channel you want, and paste its URL. It starts with `https://hooks.slack.com/`.",
      },
      { kind: "heading", text: "Discord" },
      {
        kind: "text",
        text: "In Discord, open the channel's settings, then `Integrations` and `Webhooks`. Create a webhook, copy its URL and paste it. It starts with `https://discord.com/api/webhooks/`.",
      },
      { kind: "heading", text: "Microsoft Teams" },
      {
        kind: "text",
        text: "In Teams, open the channel's `…` menu, choose `Workflows`, then `Send webhook alerts to a channel`. The workflow must allow anyone to trigger it. Paste the URL it gives you. Old connector links no longer work.",
      },
      { kind: "heading", text: "Webhook (your own server)" },
      {
        kind: "text",
        text: "We send a JSON message with a POST request to the URL. It has an `event` of `monitor.down`, `monitor.up`, `monitor.still_down` or `monitor.ssl_expiring`, plus the monitor, the incident and the time. Times in webhooks are in UTC.",
      },
      {
        kind: "text",
        text: "If you set a signing secret, each request has an `X-PingWatch-Signature` header holding `sha256=` and the HMAC-SHA256 of the exact request body, in lowercase hexadecimal. Check it so you know the request came from us. In Node.js:",
      },
      {
        kind: "code",
        title: "Verify a webhook (Node.js)",
        text: `import { createHmac, timingSafeEqual } from "node:crypto";

function isFromPingWatch(rawBody, header, secret) {
  const expected = Buffer.from(
    "sha256=" + createHmac("sha256", secret).update(rawBody).digest("hex"),
  );
  const received = Buffer.from(header ?? "");
  return received.length === expected.length && timingSafeEqual(received, expected);
}`,
      },
      { kind: "heading", text: "Reminders" },
      {
        kind: "text",
        text: "Each channel has the option `Remind me every hour while a monitor is down`. It is on by default. Turn it off if one alert is enough.",
      },
    ],
  },
  {
    id: "states",
    title: "Statuses, incidents and alerts",
    icon: WorkflowIcon,
    summary: "What Pending, Up, Down and Paused mean, and when you are told.",
    blocks: [
      {
        kind: "table",
        head: ["Status", "Meaning"],
        rows: [
          ["Pending", "Just created, with no result yet. A heartbeat monitor stays pending until its first call. One at set times is also expected from its first set time."],
          ["Up", "The last check passed."],
          ["Down", "A check failed twice in a row. There is an open incident."],
          ["Paused", "You paused it. No checks run and no alerts are sent."],
        ],
      },
      {
        kind: "steps",
        title: "What happens when something fails",
        items: [
          "A check fails. The monitor stays Up for now, so a single blip doesn't wake you.",
          "About 20 seconds later it is checked again.",
          "If that fails too, the monitor goes Down, an incident opens and a down alert is sent to the monitor's channels.",
          "While it stays down, a reminder is sent every hour to channels that have reminders on.",
          "When a check passes again, the incident closes with its duration and a recovery alert is sent.",
        ],
      },
      {
        kind: "list",
        title: "Good to know",
        items: [
          "Use `Pause` on a monitor's page before planned work. Choose `Resume` afterwards.",
          "The monitor page shows uptime for 24 hours, 7 days, 30 days and 90 days, a response time chart, its incidents and its recent checks. The chart can also show just the last hour, with a point for every minute, which suits a monitor that is checked often.",
          "Incidents and recent checks on a monitor's page show a page at a time. Use `Previous` and `Next` under the list to go further back.",
          `Check history is kept for ${historyLength(plans.free.retentionDays)} on Free, ${historyLength(plans.starter.retentionDays)} on Starter and ${historyLength(plans.pro.retentionDays)} on Pro.`,
          "Times appear in your time zone. Change it in Settings.",
        ],
      },
    ],
  },
  {
    id: "status-pages",
    title: "Status pages",
    icon: LayoutDashboardIcon,
    summary: "Show your customers whether your services are up.",
    open: [{ to: "/app/status-pages", label: "Open Status pages" }],
    blocks: [
      {
        kind: "text",
        text: "A status page is a public page that shows the current state of the monitors you choose, their uptime over the last 90 days, and recent incidents. Visitors don't need an account.",
      },
      {
        kind: "steps",
        items: [
          "Open `Status pages` and choose `New status page`.",
          "Enter a `Title`, such as your company name.",
          "Choose an `Address`. The page will be at `/s/` followed by what you type.",
          "Optionally add a `Logo URL`: a link to an image that starts with `https`.",
          "Tick `Published` when you are ready. Unticked pages can't be seen by anyone else.",
          "Choose the monitors to show and put them in order. You can give each a different name, because visitors see only that name, never your URLs or error messages.",
          "Choose `Create page`, then share its link.",
        ],
      },
      {
        kind: "list",
        title: "Good to know",
        items: [
          "Changing a page's address breaks links you have already shared.",
          "To take a page offline without deleting it, untick `Published`.",
          `You can have ${plans.free.statusPages} status page on Free, ${plans.starter.statusPages} on Starter and ${plans.pro.statusPages} on Pro.`,
        ],
      },
      { kind: "heading", text: "Your own domain (Pro plan)" },
      {
        kind: "text",
        text: "On the Pro plan a page can also be shown at a name of yours, such as `status.example.com`, with its own secure connection. Visitors see only the status page there, never the rest of PingWatch.",
      },
      {
        kind: "steps",
        title: "Use your own domain",
        items: [
          "Pick a name in front of a domain you own, such as `status.example.com`. A bare `example.com` doesn't work, because it can't have a `CNAME` record.",
          "At the company that manages your domain's DNS, add a `CNAME` record for that name. Its value is the address you use to open PingWatch, the part after `https://`.",
          "Wait a few minutes. Then edit your status page, type the name into `Your own domain` and save. We check that it leads to PingWatch, and say so if it doesn't yet. Try again later.",
          "Open `https://` followed by your name. The very first visit can take several seconds while the secure connection is set up. After that it is fast.",
        ],
      },
      {
        kind: "list",
        title: "Good to know",
        items: [
          "The page stays available at its `/s/` address too.",
          "If your DNS provider hides your address behind a proxy, such as Cloudflare's orange cloud, turn the proxy off for this record. We can't tell that it leads to us otherwise.",
          "To stop using the domain, empty the `Your own domain` box and save. Then delete the `CNAME` record at your DNS provider too: a record left behind could let someone else point your name at their page.",
          "If your plan stops including it, the domain stops showing the page. It stays saved, and you can take it off.",
          "A hidden page isn't shown at your domain either.",
        ],
      },
    ],
  },
  {
    id: "incidents",
    title: "Incidents",
    icon: TriangleAlertIcon,
    summary: "A record of every outage.",
    open: [{ to: "/app/incidents", label: "Open Incidents" }],
    blocks: [
      {
        kind: "text",
        text: "An incident starts when a monitor goes Down and ends when it is Up again. The `Incidents` page lists them all with the monitor, when it started, how long it lasted and the cause, such as `HTTP 503` or a timeout. Use the filter to show all, only open or only resolved ones. Each monitor's page also lists its own incidents.",
      },
    ],
  },
  {
    id: "plans",
    title: "Plans and billing",
    icon: CreditCardIcon,
    summary: "What each plan includes and how to change it.",
    open: [
      { to: "/app/billing", label: "Open Billing" },
      { to: "/refunds", label: "Refund policy" },
    ],
    blocks: [
      {
        kind: "table",
        head: ["", "Monitors", "Shortest check", "History", "Status pages", "Alerts"],
        rows: planRows((plan) => [
          plan.name,
          String(plan.monitors),
          checkFrequency(plan.minIntervalSec),
          historyLength(plan.retentionDays),
          String(plan.statusPages),
          plan.alerts,
        ]),
      },
      {
        kind: "steps",
        title: "Change your plan",
        items: [
          "Open `Billing` and choose a plan and a billing period, monthly or yearly.",
          "Pay on the secure page that opens. Our payment partner, Paddle, handles the payment and sends your receipt.",
          "To update your card, change plan or cancel, use `Manage subscription` on the Billing page.",
        ],
      },
      {
        kind: "list",
        title: "Good to know",
        items: [
          "If you cancel, you keep your plan until the end of the period you paid for. Then the Free limits apply.",
          "If you move to a plan with fewer monitors, the extra monitors are paused, never deleted. Pause or delete the ones you don't need and resume the rest.",
          "Refunds are explained on the refund policy page.",
        ],
      },
    ],
  },
  {
    id: "settings",
    title: "Your account",
    icon: SettingsIcon,
    summary: "Time zone, name, password and deleting your account.",
    open: [{ to: "/app/settings", label: "Open Settings" }],
    blocks: [
      {
        kind: "list",
        items: [
          "`Account name` is shown in the app. You can change it any time.",
          "Your `Email` is what you sign in with and can't be changed.",
          "`Time zone` sets the times shown in the dashboard and in email and chat alerts. Webhooks and daily uptime stay in UTC.",
          "`Password` must be at least 10 characters. If you forget it, use `Forgot your password?` on the log in page.",
          "`Delete account` removes your monitors, history, incidents, channels and status pages, and takes status pages offline. It can't be undone.",
        ],
      },
    ],
  },
  {
    id: "troubleshooting",
    title: "Questions and problems",
    icon: CircleHelpIcon,
    summary: "Answers to the most common things that go wrong.",
    blocks: [
      {
        kind: "faq",
        items: [
          {
            q: "My site is up, but PingWatch says it is down.",
            a: "Open the monitor and look at `Recent checks`. The error column says what we saw. Common causes: a firewall or bot protection that blocks us (our requests use the user agent `PingWatch/1.0`), a page that takes longer than the timeout, or a status code your `Expected status` doesn't accept.",
          },
          {
            q: 'It says "The host could not be resolved to a public address."',
            a: "We only check addresses on the public internet. `localhost`, private addresses such as 10.x.x.x, 172.16.x.x to 172.31.x.x and 192.168.x.x, and names that don't exist are refused for safety. To watch something inside a private network, use a heartbeat monitor and have it call us.",
          },
          {
            q: "I'm not getting alert emails.",
            a: "Check your spam folder. Then open `Channels`. An email channel for someone else shows `Not confirmed yet` until they click the link we sent. A channel your plan doesn't include also gets nothing. Use `Send test` to try it. Finally, open the monitor with `Edit` and make sure the channel is ticked.",
          },
          {
            q: "I added a channel, but my existing monitors don't use it.",
            a: "A new channel is used by new monitors only. Edit each existing monitor and tick the channel.",
          },
          {
            q: "Telegram says Not connected, or the test message doesn't arrive.",
            a: "Choose `Connect to Telegram` and press `Start` in the chat that opens. The link works for 15 minutes and only once, so ask for a new one if it has expired. For a group, use `Add to a group`, and make sure the bot wasn't removed or blocked since. If the page still says `Waiting for Start`, press `Start` again in Telegram.",
          },
          {
            q: "Slack, Discord or Teams doesn't show the test message.",
            a: "Check that the URL is complete and starts as shown in the `Alert channels` topic. For Teams, the workflow must allow anyone to trigger it. Create a new webhook and try again if you aren't sure.",
          },
          {
            q: "I can't save my own domain: it says the name doesn't lead to PingWatch yet.",
            a: "We look the name up when you save. Check that you added a `CNAME` record for exactly that name, with the address you use to open PingWatch as its value, and wait a few minutes: DNS changes aren't instant. If your DNS provider proxies the record (Cloudflare's orange cloud), turn that off. A bare domain such as `example.com` can't have a `CNAME`; use a name like `status.example.com`.",
          },
          {
            q: "My own domain shows an error, or the page doesn't open there.",
            a: "The page must be published and your plan must include your own domain. The first visit can take several seconds while the secure connection is set up, so try again. A browser warning about the certificate usually means the DNS record doesn't point to PingWatch (any more).",
          },
          {
            q: "My heartbeat monitor stays Pending.",
            a: "No call has arrived yet. Run your job once, or test from a command line with `curl` and the ping address. If you get `404`, the address is wrong or was replaced with a new one.",
          },
          {
            q: "My heartbeat monitor says Down, but the job ran.",
            a: "The call was late, didn't happen, or went to an old address. Open the monitor and look at `Recent calls`. Check that the job's last step is the call, that it runs only when the job succeeds, and that the server can make outbound web requests. If the job sometimes takes longer, raise the `Grace time`. For a monitor at set times, also check the `Time zone`: a server on a different clock than the one you chose is the most common cause, and the monitor's page shows the times we expect and `Next call due by`.",
          },
          {
            q: "I can't add another monitor or choose that interval.",
            a: "Your plan limits how many monitors you can have and how often they check. See `Plans and billing`. Delete monitors you don't need, or upgrade.",
          },
          {
            q: "The times look wrong.",
            a: "Set your time zone in `Settings`. Webhooks and daily uptime figures always use UTC.",
          },
        ],
      },
    ],
  },
];

/** Everything on a topic that can be searched, in lower case. */
export function searchableText(topic: Topic) {
  const parts = [topic.title, topic.summary];

  for (const block of topic.blocks) {
    switch (block.kind) {
      case "heading":
      case "text":
        parts.push(block.text);
        break;
      case "steps":
      case "list":
        parts.push(block.title ?? "", ...block.items);
        break;
      case "code":
      case "note":
        parts.push(block.title, "text" in block ? block.text : "");
        break;
      case "table":
        parts.push(...block.head, ...block.rows.flat());
        break;
      case "faq":
        parts.push(...block.items.flatMap((item) => [item.q, item.a]));
        break;
    }
  }

  return parts.join(" ").toLowerCase();
}
