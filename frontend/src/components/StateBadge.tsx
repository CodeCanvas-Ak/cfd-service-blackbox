import { getStateLabel, normalizeState } from "../constants/states";

interface StateBadgeProps {
  state?: string | null;
  label?: string;
}

export function StateBadge({ state, label }: StateBadgeProps) {
  const normalizedState = normalizeState(state);
  return <span className={`state-badge state-${normalizedState.toLowerCase()}`}>{label ?? getStateLabel(state)}</span>;
}
