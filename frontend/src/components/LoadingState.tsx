interface LoadingStateProps {
  message?: string;
}

export function LoadingState({ message = "正在加载…" }: LoadingStateProps) {
  return <div className="loading-state" role="status" aria-live="polite">{message}</div>;
}
