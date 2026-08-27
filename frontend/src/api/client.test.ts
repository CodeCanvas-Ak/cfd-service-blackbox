import { afterEach, describe, expect, it, vi } from "vitest";
import { requestJson } from "./client";

afterEach(() => vi.unstubAllGlobals());

describe("requestJson local write capability", () => {
  it("renews an expired local capability and retries the blocked local write once", async () => {
    const fetchMock = vi.fn()
      .mockResolvedValueOnce(new Response("", { status: 401 }))
      .mockResolvedValueOnce(new Response(null, { status: 204 }))
      .mockResolvedValueOnce(new Response('{"accepted":true}', { status: 200, headers: { "Content-Type": "application/json" } }));
    vi.stubGlobal("fetch", fetchMock);

    await expect(requestJson<{ accepted: boolean }>("/api/runs", {
      method: "POST",
      body: '{"scenario_id":"service.blackbox.foundation.v3"}',
    })).resolves.toEqual({ accepted: true });

    expect(fetchMock).toHaveBeenCalledTimes(3);
    expect(fetchMock.mock.calls[1]?.[0]).toBe("/api/control-capability");
  });

  it("never retries a read or a non-capability write failure", async () => {
    const readFetch = vi.fn().mockResolvedValue(new Response("", { status: 401 }));
    vi.stubGlobal("fetch", readFetch);
    await expect(requestJson("/api/status")).rejects.toMatchObject({ status: 401 });
    expect(readFetch).toHaveBeenCalledTimes(1);

    const writeFetch = vi.fn().mockResolvedValue(new Response("{}", { status: 500 }));
    vi.stubGlobal("fetch", writeFetch);
    await expect(requestJson("/api/runs", { method: "POST", body: "{}" })).rejects.toMatchObject({ status: 500 });
    expect(writeFetch).toHaveBeenCalledTimes(1);
  });
});
