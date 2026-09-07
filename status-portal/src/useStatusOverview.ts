import { useCallback, useEffect, useRef, useState } from "react";
import { getStatusOverview, type StatusOverview } from "./api";

const REFRESH_INTERVAL_MS = 30_000;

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
  const activeRequest = useRef<AbortController | null>(null);

  const refresh = useCallback(async () => {
    activeRequest.current?.abort();
    const controller = new AbortController();
    activeRequest.current = controller;
    setRefreshing(true);

    try {
      const nextData = await getStatusOverview(controller.signal);
      if (activeRequest.current === controller) {
        setData(nextData);
        setError(null);
      }
    } catch (requestError) {
      if (requestError instanceof DOMException && requestError.name === "AbortError") {
        return;
      }
      if (activeRequest.current === controller) {
        setError(requestError instanceof Error ? requestError.message : "暂时无法获取状态");
      }
    } finally {
      if (activeRequest.current === controller) {
        setInitialLoading(false);
        setRefreshing(false);
      }
    }
  }, []);

  useEffect(() => {
    void refresh();
    const timer = window.setInterval(() => void refresh(), REFRESH_INTERVAL_MS);
    return () => {
      window.clearInterval(timer);
      activeRequest.current?.abort();
    };
  }, [refresh]);

  return { data, error, initialLoading, refreshing, refresh };
}
