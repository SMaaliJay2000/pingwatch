// The API's responses. Enums arrive as snake_case text.

export type MonitorType = "http" | "keyword" | "tcp" | "ssl" | "heartbeat";
export type MonitorStatus = "pending" | "up" | "down" | "paused";
export type CheckMethod = "get" | "head" | "post";
export type KeywordMode = "contains" | "not_contains";
export type ChannelType =
  | "email"
  | "webhook"
  | "slack"
  | "discord"
  | "teams"
  | "telegram";
export type PlanTier = "free" | "starter" | "pro";
export type StatsRange = "1h" | "24h" | "7d" | "30d" | "90d";

export type Monitor = {
  id: string;
  name: string;
  type: MonitorType;
  url: string | null;
  host: string | null;
  port: number | null;
  method: CheckMethod | null;
  expectedStatus: string;
  keyword: string | null;
  keywordMode: KeywordMode | null;
  timeoutMs: number;
  intervalSec: number;
  status: MonitorStatus;
  lastCheckedAt: string | null;
  createdAt: string;
  uptime24h: number | null;
  channelIds: string[];
  /** Latest checks, oldest first. A failed check is null. */
  recentResponseMs: (number | null)[];
  /** These three are null for every type but heartbeat. */
  graceSec: number | null;
  lastPingAt: string | null;
  heartbeatToken: string | null;
  /** "HH:mm" for a job that runs at set times, with the days (0 is Sunday) and the zone. */
  scheduleTimes: string[] | null;
  scheduleDays: number[] | null;
  scheduleTimeZone: string | null;
  /** When the next call is late, once the job is being waited for. */
  pingDueAt: string | null;
};

export type Channel = {
  id: string;
  type: ChannelType;
  email: string | null;
  url: string | null;
  hasSecret: boolean;
  isVerified: boolean;
  sendReminders: boolean;
  /** Telegram: the chat that is linked, and, while a link is open, where to press Start. */
  chatName: string | null;
  telegramLink: string | null;
  telegramGroupLink: string | null;
};

export type Account = {
  id: string;
  name: string;
  plan: PlanTier;
  /** An IANA id, or null until the user chooses one. */
  timeZone: string | null;
  email: string | null;
};

export type Usage = {
  plan: PlanTier;
  monitors: { used: number; limit: number };
  statusPages: { used: number; limit: number };
  minIntervalSec: number;
  retentionDays: number;
  alertChannels: string[];
  /** The plan includes a status page domain of the customer's own. */
  customDomain: boolean;
  /** The bot's @name when Telegram is set up on the server, so it can be offered. */
  telegramBot: string | null;
};

export type SubscriptionStatus =
  | "none"
  | "active"
  | "past_due"
  | "cancelled"
  | "expired"
  | "paused";

export type BillingInterval = "monthly" | "yearly";

export type PlanChoice = {
  plan: Exclude<PlanTier, "free">;
  interval: BillingInterval;
};

export type Billing = {
  /** False when the server has no billing provider set up. */
  enabled: boolean;
  plan: PlanTier;
  status: SubscriptionStatus;
  interval: BillingInterval | null;
  /** Set when the subscription is due to be cancelled. */
  endsAt: string | null;
  canSubscribe: boolean;
  canChangePlan: boolean;
  canManage: boolean;
};

export type Checkout = { url: string; transactionId: string };

export type ChangePreview = {
  action: "charge" | "credit";
  /** In the currency's smallest unit, such as cents. */
  amount: number;
  currencyCode: string;
};

export type Paged<T> = {
  items: T[];
  page: number;
  pageSize: number;
  hasMore: boolean;
};

export type CheckResult = {
  checkedAt: string;
  isUp: boolean;
  statusCode: number | null;
  responseMs: number | null;
  error: string | null;
};

export type Incident = {
  id: string;
  monitorId: string;
  monitorName: string;
  startedAt: string;
  resolvedAt: string | null;
  cause: string;
  durationSec: number | null;
};

export type StatusPageMonitor = {
  monitorId: string;
  displayName: string | null;
};

export type StatusPage = {
  id: string;
  slug: string;
  title: string;
  logoUrl: string | null;
  isPublic: boolean;
  /** In the order the page shows them. */
  monitors: StatusPageMonitor[];
  /** A name of the customer's own that shows this page, once its DNS leads here. */
  customDomain: string | null;
};

export type OverallStatus =
  | "unknown"
  | "operational"
  | "partial_outage"
  | "major_outage";

export type PublicStatus = {
  title: string;
  logoUrl: string | null;
  overall: OverallStatus;
  updatedAt: string;
  /** The UTC date of the first entry in each monitor's days, as yyyy-mm-dd. */
  firstDay: string;
  monitors: {
    name: string;
    status: MonitorStatus;
    uptime90d: number | null;
    /** Uptime of each day, oldest first. Null means no checks that day. */
    days: (number | null)[];
  }[];
  incidents: {
    monitorName: string;
    startedAt: string;
    resolvedAt: string | null;
    durationSec: number | null;
  }[];
};

export type Stats = {
  range: StatsRange;
  uptimePct: number | null;
  checks: number;
  failures: number;
  avgMs: number | null;
  series: {
    at: string;
    checks: number;
    failures: number;
    uptimePct: number;
    avgMs: number | null;
  }[];
};
