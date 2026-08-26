import { useMutation, useQuery, useQueryClient } from "@tanstack/react-query";
import { blackboxApi } from "../../api/blackboxApi";
import type { BlackboxScheduleUpdateRequest, BlackboxSchedulesResult } from "../../api/types";

export const schedulesQueryKey = ["blackbox", "schedules"] as const;

export function useSchedules() {
  return useQuery({ queryKey: schedulesQueryKey, queryFn: blackboxApi.getSchedules });
}

export function useUpdateSchedule() {
  const queryClient = useQueryClient();
  return useMutation({
    mutationFn: ({ scheduleId, request }: { scheduleId: string; request: BlackboxScheduleUpdateRequest }) =>
      blackboxApi.updateSchedule(scheduleId, request),
    onSuccess: (updated) => {
      queryClient.setQueryData<BlackboxSchedulesResult>(schedulesQueryKey, (current) => current ? {
        ...current,
        schedules: current.schedules.map((schedule) => schedule.schedule_id === updated.schedule_id ? updated : schedule),
      } : { schedules: [updated] });
    },
  });
}
