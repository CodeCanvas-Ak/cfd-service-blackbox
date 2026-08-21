import { useQuery } from "@tanstack/react-query";
import { blackboxApi } from "../api/blackboxApi";
import { isTerminalState } from "../constants/states";

export function useActiveRunPolling(runId: string | null | undefined) {
  return useQuery({
    queryKey: ["blackbox", "run", runId],
    queryFn: () => blackboxApi.getRun(runId as string),
    enabled: Boolean(runId),
    refetchInterval: (query) => {
      if (query.state.error) return false;
      const state = query.state.data?.state;
      return !state || !isTerminalState(state) ? 800 : false;
    },
  });
}
