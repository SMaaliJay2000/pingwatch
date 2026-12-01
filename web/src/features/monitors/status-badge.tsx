import {
  CircleCheckIcon,
  CircleDashedIcon,
  CirclePauseIcon,
  CircleXIcon,
} from "lucide-react";
import { Pill } from "@/components/pill";
import type { MonitorStatus } from "@/lib/types";

const styles = {
  up: { label: "Up", icon: CircleCheckIcon, tone: "good" },
  down: { label: "Down", icon: CircleXIcon, tone: "bad" },
  paused: { label: "Paused", icon: CirclePauseIcon, tone: "quiet" },
  pending: { label: "Pending", icon: CircleDashedIcon, tone: "quiet" },
} as const;

export function StatusBadge({ status }: { status: MonitorStatus }) {
  const { label, icon, tone } = styles[status];

  return (
    <Pill tone={tone} icon={icon}>
      {label}
    </Pill>
  );
}
