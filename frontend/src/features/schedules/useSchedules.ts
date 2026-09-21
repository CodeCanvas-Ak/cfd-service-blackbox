import { useMutation, useQuery, useQueryClient } from "@tanstack/react-query";
import { blackboxApi } from "../../api/blackboxApi";
import type { BlackboxScheduleUpdateRequest, BlackboxSchedulesResult } from "../../api/types";

export const schedulesQueryKey = ["blackbox", "schedules"] as const;

export function useSchedules(visible = true) {
  return useQuery({
    queryKey: schedulesQueryKey,
    queryFn: blackboxApi.getSchedules,
    refetchInterval: visible ? 10_000 : false,
  });
}

export function useScheduleOccurrences(scheduleId: string, visible = true) {
  return useQuery({
    queryKey: [...schedulesQueryKey, scheduleId, "occurrences"],
    queryFn: () => blackboxApi.getScheduleOccurrences(scheduleId),
    enabled: Boolean(scheduleId) && visible,
    refetchInterval: visible ? 10_000 : false,
  });
}

function publishSchedule(queryClient: ReturnType<typeof useQueryClient>, updated: Awaited<ReturnType<typeof blackboxApi.updateSchedule>>) {
  queryClient.setQueryData<BlackboxSchedulesResult>(schedulesQueryKey, (current) => current ? {
    ...current,
    schedules: current.schedules.map((schedule) => schedule.schedule_id === updated.schedule_id ? updated : schedule),
  } : { schedules: [updated] });
}

export function useUpdateSchedule() {
  const queryClient = useQueryClient();
  return useMutation({
    mutationFn: ({ scheduleId, request }: { scheduleId: string; request: BlackboxScheduleUpdateRequest }) =>
      blackboxApi.updateSchedule(scheduleId, request),
    onSuccess: (updated) => publishSchedule(queryClient, updated),
  });
}
