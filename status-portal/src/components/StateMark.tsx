import { AlertTriangle, CheckCircle2, CircleHelp, LoaderCircle } from "lucide-react";
import type { PublicState } from "../api";
import { STATE_PRESENTATION } from "../statusPresentation";

const ICONS = {
  HEALTHY: CheckCircle2,
  CHECKING: LoaderCircle,
  ATTENTION: AlertTriangle,
  UNKNOWN: CircleHelp,
} as const;

interface StateMarkProps {
  state: PublicState;
  compact?: boolean;
  labelOverride?: string;
}

export function StateMark({ state, compact = false, labelOverride }: StateMarkProps) {
  const presentation = STATE_PRESENTATION[state];
  const Icon = ICONS[state];
  return (
    <span className={`state-mark state-mark--${presentation.tone}`}>
      <Icon aria-hidden="true" size={compact ? 15 : 18} strokeWidth={2.2} />
      {labelOverride ?? (compact ? presentation.shortLabel : presentation.label)}
    </span>
  );
}
