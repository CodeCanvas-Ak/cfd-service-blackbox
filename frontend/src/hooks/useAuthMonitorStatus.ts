import { useQuery } from "@tanstack/react-query";
import { blackboxApi } from "../api/blackboxApi";

export const authMonitorStatusQueryKey = ["blackbox", "auth-monitor-status"] as const;

/** Reads the local redacted monitor snapshot; this hook never starts the monitor. */
export function useAuthMonitorStatus() {
  return useQuery({
    queryKey: authMonitorStatusQueryKey,
    queryFn: blackboxApi.getAuthMonitorStatus,
    refetchInterval: 5_000,
  });
}
