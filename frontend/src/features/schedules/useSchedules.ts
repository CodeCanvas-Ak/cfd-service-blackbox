import { useQuery } from "@tanstack/react-query";
import { blackboxApi } from "../../api/blackboxApi";

export const schedulesQueryKey = ["blackbox", "schedules"] as const;

export function useSchedules() {
  return useQuery({ queryKey: schedulesQueryKey, queryFn: blackboxApi.getSchedules });
}
