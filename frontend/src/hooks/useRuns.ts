import { useMutation, useQuery, useQueryClient } from "@tanstack/react-query";
import { blackboxApi } from "../api/blackboxApi";
import type { BlackboxRunRequest } from "../api/types";

export const runsQueryKey = ["blackbox", "runs"] as const;

export function useRuns() {
  return useQuery({ queryKey: runsQueryKey, queryFn: blackboxApi.getRuns });
}

export function useCreateRun() {
  const queryClient = useQueryClient();
  return useMutation({
    mutationFn: (request: BlackboxRunRequest) => blackboxApi.createRun(request),
    onSuccess: () => {
      // Refresh the dashboard in the background; the detail surface must open
      // as soon as the run has been accepted instead of waiting for both reads.
      void queryClient.invalidateQueries({ queryKey: runsQueryKey });
      void queryClient.invalidateQueries({ queryKey: ["blackbox", "status"] });
    },
  });
}

export function useCancelRun() {
  const queryClient = useQueryClient();
  return useMutation({
    mutationFn: (runId: string) => blackboxApi.cancelRun(runId),
    onSuccess: async () => {
      await queryClient.invalidateQueries({ queryKey: runsQueryKey });
      await queryClient.invalidateQueries({ queryKey: ["blackbox", "status"] });
    },
  });
}
