import { useEffect, useMemo, useState } from "react";
import { keepPreviousData, useInfiniteQuery, useMutation, useQuery, useQueryClient } from "@tanstack/react-query";
import { blackboxApi } from "../api/blackboxApi";
import type { BlackboxHistoryQuery, BlackboxHistoryResult, BlackboxRun, BlackboxRunRequest } from "../api/types";

export const runsQueryKey = ["blackbox", "runs"] as const;

export function useRuns() {
  return useQuery({ queryKey: runsQueryKey, queryFn: () => blackboxApi.getRuns({ page_size: 200 }) });
}

export type RunHistoryQuery = Omit<BlackboxHistoryQuery, "cursor">;

interface RunHistoryPage extends BlackboxHistoryResult {
  query_snapshot: RunHistoryQuery;
}

export function useRunHistory(query: RunHistoryQuery) {
  const result = useInfiniteQuery({
    queryKey: [...runsQueryKey, "paged", query],
    initialPageParam: "",
    queryFn: async ({ pageParam }): Promise<RunHistoryPage> => ({
      ...await blackboxApi.getRuns({ ...query, cursor: pageParam || undefined }),
      query_snapshot: { ...query, states: query.states ? [...query.states] : undefined },
    }),
    getNextPageParam: (lastPage, allPages) => {
      const nextCursor = lastPage.has_more ? lastPage.next_cursor : null;
      if (!nextCursor) return undefined;
      const cursorAlreadyUsed = allPages.slice(0, -1).some((page) => page.next_cursor === nextCursor);
      return cursorAlreadyUsed ? undefined : nextCursor;
    },
    placeholderData: keepPreviousData,
  });

  const [committedData, setCommittedData] = useState<typeof result.data>(undefined);
  useEffect(() => {
    // The committed snapshot intentionally survives a failed query-key change.
    // oxlint-disable-next-line react/set-state-in-effect -- the network result is the external state synchronized here
    if (result.data && !result.isPlaceholderData) setCommittedData(result.data);
  }, [result.data, result.isPlaceholderData]);

  const data = result.data ?? committedData;
  const pages = data?.pages;
  const runs = useMemo(() => mergeHistoryRuns(pages), [pages]);
  const isShowingPreviousData = result.isPlaceholderData || (!result.data && Boolean(committedData));

  return {
    ...result,
    data,
    runs,
    committedQuery: pages?.[0]?.query_snapshot,
    isShowingPreviousData,
  };
}

function mergeHistoryRuns(pages: readonly RunHistoryPage[] | undefined): BlackboxRun[] {
  const uniqueRuns = new Map<string, BlackboxRun>();
  for (const page of pages ?? [])
    for (const run of page.runs)
      if (!uniqueRuns.has(run.run_id)) uniqueRuns.set(run.run_id, run);
  return [...uniqueRuns.values()];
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
