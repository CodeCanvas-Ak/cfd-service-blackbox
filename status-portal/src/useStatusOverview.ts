import { useCallback, useEffect, useRef, useState } from "react";
import { getStatusOverview, type StatusOverview } from "./api";

const REFRESH_INTERVAL_MS = 30_000;
const ACTIVE_REFRESH_INTERVAL_MS = 1_000;

export interface OverviewQuery {
  data: StatusOverview | null;
  error: string | null;
  initialLoading: boolean;
  refreshing: boolean;
  refresh: () => Promise<void>;
}

export function useStatusOverview(): OverviewQuery {
  const [data, setData] = useState<StatusOverview | null>(null);
  const [error, setError] = useState<string | null>(null);
  const [initialLoading, setInitialLoading] = useState(true);
  const [refreshing, setRefreshing] = useState(false);
  const activeRequest = useRef<{ controller: AbortController; promise: Promise<void> } | null>(null);
  const pollingInterval = useRef(REFRESH_INTERVAL_MS);
  const hasCheckingState = data?.state === "CHECKING" || data?.checks.some((check) => check.state === "CHECKING") === true;

  const refresh = useCallback(() => {
    if (activeRequest.current) return activeRequest.current.promise;

    const controller = new AbortController();
    const promise = (async () => {
      setRefreshing(true);

      try {
        const nextData = await getStatusOverview(controller.signal);
        if (activeRequest.current?.controller === controller) {
          setData(nextData);
          setError(null);
          pollingInterval.current = nextData.state === "CHECKING" || nextData.checks.some((check) => check.state === "CHECKING")
            ? ACTIVE_REFRESH_INTERVAL_MS
            : REFRESH_INTERVAL_MS;
        }
      } catch (requestError) {
        if (requestError instanceof DOMException && requestError.name === "AbortError") {
          return;
        }
        if (activeRequest.current?.controller === controller) {
          setError(requestError instanceof Error ? requestError.message : "暂时无法获取状态");
        }
      } finally {
        if (activeRequest.current?.controller === controller) {
          activeRequest.current = null;
          setInitialLoading(false);
          setRefreshing(false);
        }
      }
    })();
    activeRequest.current = { controller, promise };
    return promise;
  }, []);

  useEffect(() => {
    pollingInterval.current = hasCheckingState ? ACTIVE_REFRESH_INTERVAL_MS : REFRESH_INTERVAL_MS;
  }, [hasCheckingState]);

  useEffect(() => {
    let disposed = false;
    let timer: number | undefined;

    const poll = async () => {
      await refresh();
      if (!disposed) timer = window.setTimeout(() => void poll(), pollingInterval.current);
    };

    void poll();
    return () => {
      disposed = true;
      if (timer !== undefined) window.clearTimeout(timer);
      activeRequest.current?.controller.abort();
    };
  }, [refresh]);

  return { data, error, initialLoading, refreshing, refresh };
}
