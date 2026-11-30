import {
  CircleCheckIcon,
  CircleDashedIcon,
  CirclePauseIcon,
  CircleXIcon,
} from "lucide-react";
import { Badge } from "@/components/ui/badge";
import type { MonitorStatus } from "@/lib/types";

// An icon and a word, so colour is never the only signal.
const styles = {
  up: {
    label: "Up",
    icon: CircleCheckIcon,
    color: "text-emerald-600 dark:text-emerald-400",
  },
  down: { label: "Down", icon: CircleXIcon, color: "text-destructive" },
  paused: {
    label: "Paused",
    icon: CirclePauseIcon,
    color: "text-muted-foreground",
  },
  pending: {
    label: "Pending",
    icon: CircleDashedIcon,
    color: "text-muted-foreground",
  },
};

export function StatusBadge({ status }: { status: MonitorStatus }) {
  const { label, icon: Icon, color } = styles[status];

  return (
    <Badge variant="outline">
      <Icon className={color} />
      {label}
    </Badge>
  );
}
