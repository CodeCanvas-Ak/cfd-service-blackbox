import { useMutation, useQuery, useQueryClient } from "@tanstack/react-query";
import { blackboxApi } from "../../api/blackboxApi";
import type { AcceptanceBatch, AcceptanceBatchCreateRequest, AcceptanceBatchesResult, AcceptanceTrackUpdateRequest } from "../../api/types";

export const acceptanceBatchesQueryKey = ["blackbox", "acceptance-batches"] as const;

export function useAcceptanceBatches() {
  return useQuery({ queryKey: acceptanceBatchesQueryKey, queryFn: blackboxApi.getAcceptanceBatches });
}

function replaceBatch(current: AcceptanceBatchesResult | undefined, batch: AcceptanceBatch): AcceptanceBatchesResult {
  if (!current) return { batches: [batch] };
  const found = current.batches.some((item) => item.batch_id === batch.batch_id);
  return { batches: found ? current.batches.map((item) => item.batch_id === batch.batch_id ? batch : item) : [batch, ...current.batches] };
}

export function useCreateAcceptanceBatch() {
  const queryClient = useQueryClient();
  return useMutation({
    mutationFn: (request: AcceptanceBatchCreateRequest) => blackboxApi.createAcceptanceBatch(request),
    onSuccess: (batch) => queryClient.setQueryData<AcceptanceBatchesResult>(acceptanceBatchesQueryKey, (current) => replaceBatch(current, batch)),
  });
}

export function useUpdateAcceptanceTrack() {
  const queryClient = useQueryClient();
  return useMutation({
    mutationFn: ({ batchId, trackId, request }: { batchId: string; trackId: string; request: AcceptanceTrackUpdateRequest }) => blackboxApi.updateAcceptanceTrack(batchId, trackId, request),
    onSuccess: (batch) => queryClient.setQueryData<AcceptanceBatchesResult>(acceptanceBatchesQueryKey, (current) => replaceBatch(current, batch)),
  });
}
