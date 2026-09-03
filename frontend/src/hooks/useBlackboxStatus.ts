import { useQuery } from "@tanstack/react-query";
import { blackboxApi } from "../api/blackboxApi";

export const blackboxStatusQueryKey = ["blackbox", "status"] as const;

export function useBlackboxStatus() {
  return useQuery({ queryKey: blackboxStatusQueryKey, queryFn: blackboxApi.getStatus, refetchInterval: 5_000 });
}
