// The API's responses. Enums arrive as snake_case text.

export type MonitorType = "http" | "keyword" | "tcp" | "ssl";
export type MonitorStatus = "pending" | "up" | "down" | "paused";
export type CheckMethod = "get" | "head" | "post";
export type KeywordMode = "contains" | "not_contains";
export type ChannelType = "email" | "webhook" | "slack" | "discord";
export type PlanTier = "free" | "starter" | "pro";
export type StatsRange = "24h" | "7d" | "30d" | "90d";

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
};

export type Channel = {
  id: string;
  type: ChannelType;
  email: string | null;
  url: string | null;
  hasSecret: boolean;
  isVerified: boolean;
  sendReminders: boolean;
};

export type Account = { id: string; name: string; plan: PlanTier };

export type Usage = {
  plan: PlanTier;
  monitors: { used: number; limit: number };
  minIntervalSec: number;
  alertChannels: string[];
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
