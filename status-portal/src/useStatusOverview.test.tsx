import { act, renderHook } from "@testing-library/react";
import { afterEach, describe, expect, it, vi } from "vitest";
import { useStatusOverview } from "./useStatusOverview";

const apiMocks = vi.hoisted(() => ({
  getStatusOverview: vi.fn(),
}));

vi.mock("./api", () => ({
  getStatusOverview: apiMocks.getStatusOverview,
}));

function deferred<T>() {
  let resolve!: (value: T) => void;
  const promise = new Promise<T>((nextResolve) => { resolve = nextResolve; });
  return { promise, resolve };
}

afterEach(() => {
  vi.useRealTimers();
  vi.clearAllMocks();
});

describe("useStatusOverview", () => {
  it("waits for the current checking request before polling again", async () => {
    vi.useFakeTimers();
    const checking = { state: "CHECKING", checks: [{ state: "CHECKING" }] };
    const healthy = { state: "HEALTHY", checks: [{ state: "HEALTHY" }] };
    const pendingResponse = deferred<typeof healthy>();
    apiMocks.getStatusOverview
      .mockResolvedValueOnce(checking)
      .mockReturnValueOnce(pendingResponse.promise)
      .mockResolvedValue(healthy);

    const { result, unmount } = renderHook(() => useStatusOverview());
    await act(async () => { await Promise.resolve(); });
    expect(result.current.data).toEqual(checking);

    await act(async () => {
      vi.advanceTimersByTime(1_000);
      await Promise.resolve();
    });
    expect(apiMocks.getStatusOverview).toHaveBeenCalledTimes(2);

    await act(async () => {
      vi.advanceTimersByTime(3_000);
      await Promise.resolve();
    });
    expect(apiMocks.getStatusOverview).toHaveBeenCalledTimes(2);

    await act(async () => {
      pendingResponse.resolve(healthy);
      await pendingResponse.promise;
    });
    expect(result.current.data).toEqual(healthy);
    unmount();
  });
});
