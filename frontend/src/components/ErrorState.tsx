interface ErrorStateProps {
  message?: string;
  onRetry?: () => void;
}

export function ErrorState({ message = "暂时无法读取数据。", onRetry }: ErrorStateProps) {
  return <div className="error-state" role="alert"><p>{message}</p>{onRetry ? <button type="button" onClick={onRetry}>重新读取</button> : null}</div>;
}
