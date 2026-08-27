import type { ReactNode } from "react";
import { QueryClient, QueryClientProvider } from "@tanstack/react-query";
import { act, renderHook, waitFor } from "@testing-library/react";
import { afterEach, describe, expect, it, vi } from "vitest";
import { blackboxApi } from "../api/blackboxApi";
import type { BlackboxHistoryResult } from "../api/types";
import { useRunHistory } from "./useRuns";

vi.mock("../api/blackboxApi", () => ({
  blackboxApi: { getRuns: vi.fn() },
}));

const getRunsMock = vi.mocked(blackboxApi.getRuns);

function createWrapper() {
  const queryClient = new QueryClient({ defaultOptions: { queries: { retry: false, gcTime: Infinity } } });
  return function Wrapper({ children }: { children: ReactNode }) {
    return <QueryClientProvider client={queryClient}>{children}</QueryClientProvider>;
  };
}

function deferred<T>() {
  let resolve!: (value: T) => void;
  let reject!: (reason?: unknown) => void;
  const promise = new Promise<T>((resolvePromise, rejectPromise) => {
    resolve = resolvePromise;
    reject = rejectPromise;
  });
  return { promise, resolve, reject };
}

afterEach(() => vi.clearAllMocks());

describe("useRunHistory", () => {
  it("deduplicates overlapping pages and stops on a repeated cursor", async () => {
    getRunsMock
      .mockResolvedValueOnce({
        runs: [{ run_id: "run-new", scenario_id: "scenario", state: "PASSED" }],
        next_cursor: "cursor-a",
        has_more: true,
      })
      .mockResolvedValueOnce({
        runs: [
          { run_id: "run-new", scenario_id: "scenario", state: "PASSED" },
          { run_id: "run-old", scenario_id: "scenario", state: "FAILED" },
        ],
        next_cursor: "cursor-a",
        has_more: true,
      });

    const { result } = renderHook(() => useRunHistory({ page_size: 50 }), { wrapper: createWrapper() });
    await waitFor(() => expect(result.current.hasNextPage).toBe(true));

    await act(async () => { await result.current.fetchNextPage(); });

    await waitFor(() => expect(result.current.runs.map((run) => run.run_id)).toEqual(["run-new", "run-old"]));
    await waitFor(() => expect(result.current.hasNextPage).toBe(false));
    expect(getRunsMock).toHaveBeenNthCalledWith(2, { page_size: 50, cursor: "cursor-a" });
  });

  it("keeps the last committed query snapshot when a new filter fails", async () => {
    getRunsMock.mockResolvedValueOnce({
      runs: [{ run_id: "run-pass", scenario_id: "scenario", state: "PASSED" }],
      next_cursor: null,
      has_more: false,
    });
    const failedQuery = deferred<BlackboxHistoryResult>();
    getRunsMock.mockReturnValueOnce(failedQuery.promise);

    const { result, rerender } = renderHook(
      ({ state }: { state?: "FAILED" }) => useRunHistory({ page_size: 50, states: state ? [state] : undefined }),
      { initialProps: { state: undefined as "FAILED" | undefined }, wrapper: createWrapper() },
    );
    await waitFor(() => expect(result.current.runs[0]?.run_id).toBe("run-pass"));

    rerender({ state: "FAILED" });
    await waitFor(() => expect(result.current.isShowingPreviousData).toBe(true));
    expect(result.current.committedQuery?.states).toBeUndefined();
    expect(result.current.runs[0]?.run_id).toBe("run-pass");

    failedQuery.reject(new Error("history offline"));
    await waitFor(() => expect(result.current.error).toBeInstanceOf(Error));
    expect(result.current.committedQuery?.states).toBeUndefined();
    expect(result.current.runs[0]?.run_id).toBe("run-pass");
  });

  it("does not let a stale response replace the latest query", async () => {
    const oldQuery = deferred<BlackboxHistoryResult>();
    const latestQuery = deferred<BlackboxHistoryResult>();
    getRunsMock.mockReturnValueOnce(oldQuery.promise).mockReturnValueOnce(latestQuery.promise);

    const { result, rerender } = renderHook(
      ({ scenarioId }: { scenarioId: string }) => useRunHistory({ page_size: 50, scenario_id: scenarioId }),
      { initialProps: { scenarioId: "scenario-old" }, wrapper: createWrapper() },
    );
    rerender({ scenarioId: "scenario-latest" });
    latestQuery.resolve({ runs: [{ run_id: "run-latest", scenario_id: "scenario-latest", state: "FAILED" }], next_cursor: null, has_more: false });
    await waitFor(() => expect(result.current.runs[0]?.run_id).toBe("run-latest"));

    oldQuery.resolve({ runs: [{ run_id: "run-stale", scenario_id: "scenario-old", state: "PASSED" }], next_cursor: null, has_more: false });
    await act(async () => { await oldQuery.promise; });

    expect(result.current.runs[0]?.run_id).toBe("run-latest");
    expect(result.current.committedQuery?.scenario_id).toBe("scenario-latest");
  });
});
