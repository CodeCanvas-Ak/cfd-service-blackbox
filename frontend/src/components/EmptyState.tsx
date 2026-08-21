interface EmptyStateProps {
  message?: string;
  actionLabel?: string;
  onAction?: () => void;
}

export function EmptyState({ message = "暂无数据。", actionLabel, onAction }: EmptyStateProps) {
  return <div className="empty-state"><p>{message}</p>{actionLabel && onAction ? <button type="button" onClick={onAction}>{actionLabel}</button> : null}</div>;
}
