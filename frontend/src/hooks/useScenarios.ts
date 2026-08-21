import { useQuery } from "@tanstack/react-query";
import { blackboxApi } from "../api/blackboxApi";

export const scenariosQueryKey = ["blackbox", "scenarios"] as const;

export function useScenarios() {
  return useQuery({ queryKey: scenariosQueryKey, queryFn: blackboxApi.getScenarios });
}
